using System;
using System.Linq;
using Godot;

internal partial class CampusView
{
    // A facade bay is measured between jambs. Local +Z always faces the parcel, even on a reversed ring.
    private void M02SurveyShell(string id, CampusSurveyView survey, Func<CampusPoint,double,Vector3> at, int top)
    {
        var level=survey.Level;
        var saved=_frame;
        var ring=level.Outline;
        float scale=(at(ring[0],1)-at(ring[0],0)).Length();
        double winding=CampusBoundary.Edges(ring).Sum(edge=>edge.A.X*edge.B.Z-edge.B.X*edge.A.Z);
        bool ground=level.Storey==0, crown=level.Storey==top;
        foreach(var edge in CampusBoundary.Edges(ring)) {
            var a=winding>0?edge.B:edge.A;
            var b=winding>0?edge.A:edge.B;
            var start=at(a,0); var delta=at(b,0)-start; var mid=start+.5f*delta;
            float length=delta.Length()/scale;
            if(length<1.2f)continue;
            var basis=saved*At(mid.X,mid.Y,mid.Z,-Mathf.RadToDeg(Mathf.Atan2(delta.Z,delta.X)),scale);
            float Along(CampusPoint p)=>(at(p,0)-mid).Dot(delta.Normalized())/scale;
            bool end=Math.Abs(a.X-b.X)<.01;
            bool front=Math.Abs(a.Z-b.Z)<.01 && a.Z>ring.Average(p=>p.Z);
            var gaps=survey.Doors.Where(o=>o.To==0 || o.Kind=="skybridge").Select(o=>(Point:o.Kind=="skybridge" && !CampusBoundary.On(a,b,o.At) && o.Far.HasValue?o.Far.Value:o.At, Width:(float)o.Width,Door:true)).Concat((level.FittedWindows??[]).Select(p=>(Point:p.At,Width:1.2f,Door:false))).Where(o=>CampusBoundary.On(a,b,o.Point)).OrderBy(o=>Along(o.Point)).ToArray();
            float cursor=-length*.5f;
            void Span(float left,float right) {
                float span=right-left;
                if(span<.6f)return;
                float spacing=id switch {"BP11"=>3,"BP12"=>3.4f,"BP13"=>6,"BP14"=>4.5f,"BP15"=>7,"BP16"=>5.5f,"BP17"=>3.8f,"BP18"=>5.2f,"BP19"=>6,_=>5.8f};
                int count=Math.Clamp((int)MathF.Round(span/spacing),1,20);
                for(int j=0;j<count;j++) {
                    float w=span/count;
                    _frame=basis*At(left+(j+.5f)*w,0,0);
                    M02Bay(id,w,level,ground,crown,end,front,j,count);
                }
            }
            foreach(var opening in gaps) {
                float x=Along(opening.Point),half=Math.Max(.75f,opening.Width*.5f+.18f);
                Span(cursor,x-half);cursor=Math.Max(cursor,x+half);
                if(ground && opening.Door){_frame=basis*At(x,0,0);M02Porch(id,half);}
            }
            Span(cursor,length*.5f);
            _frame=basis;
            if(crown && !end)M02RoofCut(id,length,front);
            M02SiteEdge(id,length,front,end,ground && gaps.Length==0,crown);
        }
        _frame=saved;
    }

    // Opaque details sit on the exterior face of the original cut wall. The interior stays open to the camera.
    private void M02Bay(string id,float w,CampusLevelPlan level,bool ground,bool crown,bool end,bool front,int bay,int count)
    {
        float jamb=-w*.5f+.17f;
        string wall=M02Wall(level.Wall,id);
        switch(id) {
            case "BP11": // weatherboard over a stone curb, tool windows and exposed rafter tails
                Box(0,.23f,.20f,w,.46f,.41f,"726e5d");
                for(int i=0;i<3;i++)Piece(Form.Block,0,.59f+i*.25f,.21f,w-.03f,.27f,.18f,i==1?"af8355":"bf9564",0,7);
                Box(0,1.44f,.17f,w-.22f,.61f,.17f,"4e6054");
                for(int s=-1;s<=1;s+=2)Box(s*w*.21f,1.46f,.28f,w*.36f,.40f,.08f,"90afa1");
                Box(jamb,1.08f,.34f,.18f,2.10f,.22f,Cedar);
                Beam(new(jamb,1.48f,.28f),new(jamb,2.09f,1.04f),.15f,.18f,Cedar);break;
            case "BP12": // studio isolation booths: heavy masonry alternating with deep fluted acoustic screens
                Box(0,.40f,.22f,w,.80f,.43f,"854f43");
                Box(0,.85f,.24f,w,.15f,.53f,"c09676");
                Box(jamb,1.26f,.24f,.42f,2.54f,.51f,"ac715b");
                Box(.12f,1.64f,.19f,w-.65f,1.44f,.22f,"435953");
                for(int i=-1;i<=1;i++)Piece(Form.Block,.12f+i*w*.23f,1.7f,.36f,.20f,1.46f,.30f,"b38a64",18);
                Box(0,2.51f,.22f,w,.23f,.54f,wall);
                if(front && bay%2==0)Box(0,2.78f,.21f,w*.64f,.35f,.50f,"aa7057");break;
            case "BP13": // concrete loading frames with a blue-grey ribbed spandrel and ochre travelling beam
                Box(0,.38f,.22f,w,.72f,.57f,"8c9793");
                Box(0,1.35f,.23f,w-.45f,1.31f,.28f,"657e80");
                Box(jamb,1.47f,.34f,.42f,2.91f,.67f,wall);
                Box(0,2.41f,.23f,w,.57f,.47f,"aeb6ab");
                Box(0,2.83f,.51f,w,.23f,.47f,Brass);
                if(_lod>0)for(int k=-1;k<=1;k++)Box(k*w*.25f,1.31f,.4f,.11f,1.27f,.12f,"96a9a1");
                if(ground && front && bay%2==0){Box(0,.16f,.91f,w*.83f,.32f,1.27f,"a7aaa0");Box(0,.32f,1.51f,w*.81f,.1f,.15f,Brass);}break;
            case "BP14": // reflective alternating curtain-wall facets in bronze pressure caps
                Piece(Form.Block,0,1.34f,.25f,w-.10f,2.48f,.16f,bay%2==0?"528189":"638e90");
                Piece(Form.Pane,0,1.58f,.35f,w-.29f,1.76f,.06f,"74a5a5");
                Box(0,.36f,.38f,w,.34f,.16f,"435f66");
                Box(jamb,1.44f,.47f,.16f,2.87f,.37f,Brass);
                Box(0,2.72f,.39f,w,.14f,.33f,"b7996e");
                if(ground && bay%2==0)Bevel(0,.13f,.76f,w*.82f,.27f,.86f,"acafa2");break;
            case "BP15": // paired V-frames carry the atrium perimeter and a projecting glazed gallery
                Box(0,.24f,.35f,w,.45f,.86f,"838f83");
                Piece(Form.Pane,0,1.44f,.25f,w-.2f,2.32f,.17f,"83abaa");
                Beam(new(-w*.46f,2.69f,.47f),new(0,.45f,.47f),.26f,.32f,"aa6e4f");
                Beam(new(0,.45f,.47f),new(w*.46f,2.69f,.47f),.26f,.32f,"aa6e4f");
                Box(0,2.78f,.46f,w,.24f,.66f,Cream);
                if(!ground && front){Box(0,.20f,1.01f,w,.18f,1.31f,Cream);Box(0,1.07f,1.6f,w,.10f,.12f,Iron);Box(jamb,.67f,1.6f,.10f,.85f,.12f,Iron);}break;
            case "BP16": // plank barn walls rest on cobbles, strap bracing alternates with clerestories
                Box(0,.28f,.26f,w,.56f,.56f,"807869");
                Box(0,1.28f,.22f,w-.06f,1.56f,.26f,"9b503c");
                for(int j=-1;j<=1;j++)Box(j*w*.31f,1.26f,.40f,.13f,1.56f,.13f,"b16b4a");
                Beam(new(-w*.46f,.59f,.49f),new(w*.46f,1.98f,.49f),.14f,.15f,Cream);
                if(bay%2==0)Beam(new(w*.46f,.59f,.49f),new(-w*.46f,1.98f,.49f),.14f,.15f,Cream);
                Box(0,2.16f,.24f,w,.24f,.52f,Cedar);break;
            case "BP17": // brick corner office: projecting oriels above a continuous display plinth
                Box(0,.47f,.26f,w,.94f,.56f,wall);
                Box(jamb,1.33f,.32f,.47f,2.66f,.62f,wall);
                Bevel(.15f,1.52f,.49f,w*.71f,1.34f,.76f,"546f64");
                Box(.15f,1.56f,.90f,w*.53f,.89f,.08f,"88aaa3");
                Box(.15f,1.56f,.97f,.10f,.99f,.09f,Cream);
                Bevel(.15f,.85f,.54f,w*.81f,.23f,.99f,Cream);
                Bevel(.15f,2.24f,.54f,w*.81f,.25f,.99f,Cream);
                if(ground && (bay==0||bay==count-1))Piece(Form.Block,.1f,2.53f,.77f,w*.90f,.17f,1.8f,"52786d",0,10);break;
            case "BP18": // slatted verandah and tapered shade brackets around a low timber pavilion
                Box(0,.08f,.91f,w,.18f,1.95f,"bd9b72");
                Box(jamb,1.36f,1.72f,.19f,2.72f,.23f,Cedar);
                Beam(new(jamb,1.84f,1.68f),new(jamb,2.66f,.85f),.14f,.18f,Cedar);
                for(int i=0;i<4;i++)Piece(Form.Block,0,2.53f+i*.055f,.4f+i*.52f,w-.02f,.15f,.43f,"a4b393",0,-11);
                Box(0,2.58f,2.04f,w,.29f,.20f,"657e6c");break;
            case "BP19": // split basement spandrels from the high-rise curtain wall
                if(level.Storey<1) {
                    Box(0,.43f,.33f,w,.86f,.66f,"888f84");
                    Box(0,1.64f,.23f,w-.38f,1.43f,.24f,Iron);
                    for(int k=0;k<3;k++)Box(0,1.11f+.48f*k,.40f,w-.34f,.15f,.29f,"9da79a");
                    Box(jamb,1.39f,.39f,.48f,2.78f,.70f,"b4b8a9");
                    Box(jamb,.79f,.77f,.5f,.41f,.12f,Brass);
                }else{
                    Box(0,1.16f,.20f,w,2.2f,.22f,"5b7d84");
                    Box(0,1.94f,.35f,w,.20f,.33f,"a5b4aa");
                    Bevel(jamb,1.48f,.45f,.76f,2.95f,.79f,"adb7a9");
                }break;
            case "BP20": // service racks alternate filtered air intakes with paired supply and return risers
                Box(0,.36f,.20f,w,.72f,.47f,"909f93");
                Box(0,1.61f,.27f,w-.23f,1.83f,.35f,wall);
                if(bay%2==0){Box(0,1.63f,.51f,w*.70f,1.43f,.24f,"47615c");for(int k=0;k<4;k++)Piece(Form.Block,0,1.10f+k*.33f,.71f,w*.72f,.13f,.27f,"98aba1",0,18);}
                else{foreach(int side in new[]{-1,1}){float x=side*w*.18f;Disc(x,1.50f,.59f,.29f,2.68f,.29f,side<0?"ad865e":"6b9490");for(int k=0;k<2;k++)Disc(x,.68f+k*1.28f,.59f,.39f,.13f,.39f,Iron);}}
                Box(0,2.66f,.37f,w,.25f,.71f,"71867a");break;
        }
    }

    private void M02Porch(string id,float half)
    {
        // Jamb spacing derives from the real opening. No geometry crosses the passage below head height.
        float span=2*half+1.25f;
        float depth=id switch {"BP13" or "BP19"=>2.3f,"BP18"=>2.0f,"BP11"=>1.2f,_=>1.65f};
        float y=id switch {"BP13" or "BP19"=>3.15f,"BP16"=>3.3f,_=>2.66f};
        string trim=id switch {"BP12" or "BP17"=>"526f62","BP13" or "BP14"=>Brass,"BP20"=>"728a80","BP19"=>Iron,_=>Cedar};
        Box(0,.02f,depth*.54f,span,.055f,depth+.12f,id is "BP11" or "BP16"?"b99a78":"afafa0");
        foreach(int s in new[]{-1,1}) {
            float x=s*(half+.29f);
            if(id=="BP14")Disc(x,y*.50f,.60f,.34f,y,.34f,Brass);
            else Box(x,y*.5f,.64f,.26f,y,.34f,trim);
            if(id is "BP13" or "BP19") {Bevel(x,.38f,depth-.2f,.42f,.76f,.42f,Brass);Box(x,.43f,depth-.20f,.44f,.17f,.44f,Iron);}
            if(id=="BP16")Beam(new(x,y-.66f,.55f),new(x,y,depth),.19f,.21f,Cream);
        }
        if(id is "BP11" or "BP16")Piece(Form.Wedge,0,y+.36f,depth*.50f,depth+.40f,.72f,span+.48f,trim,90);
        else if(id=="BP12"){
            for(int k=0;k<3;k++)Box(0,y+k*.16f,depth*.5f,span+.94f-k*.3f,.17f,depth+.46f-k*.25f,k==1?Cream:trim);
        }else if(id=="BP14")Piece(Form.Lens,0,y+.08f,depth*.50f,span+.76f,.31f,depth+.75f,trim);
        else if(id=="BP15"){Piece(Form.Wedge,0,y+.40f,depth*.50f,depth+.45f,.80f,span+.85f,"84acaa",90);Box(0,y,.85f,span+.86f,.20f,depth+.5f,Cream);}
        else Piece(Form.Block,0,y,depth*.5f,span+.65f,.24f,depth+.45f,trim,0,id=="BP18"?-8:0);
    }

    private void M02RoofCut(string id,float length,bool front)
    {
        // Only the eave strip is retained in section; the central volume is playable.
        switch(id) {
            case "BP11":
                Piece(Form.Block,0,2.18f,.48f,length+.30f,.19f,1.37f,"7e9281",0,front?12:-12);
                Box(0,2.07f,1.14f,length+.37f,.17f,.15f,"64796c");break;
            case "BP12":
                for(int k=0;k<3;k++)Box(0,2.75f+k*.27f,.31f,length*(.57f-k*.11f),.31f,.65f,k==2?Cream:"9e6653");break;
            case "BP13":{
                int n=Math.Max(2,(int)(length/7));float w=length/n;
                for(int j=0;j<n;j++){float x=(j+.5f)*w-length/2;Custom("m02.northlight",()=>M02Prism([new(-.5f,0),new(.5f,0),new(.5f,1)]),x,2.72f,.39f,w-.09f,1.38f,1.45f,"7e9388");Box(x+w*.5f-.04f,3.34f,.39f,.13f,1.14f,1.39f,"82aeac");}break;}
            case "BP14":Box(0,3.01f,.32f,length+.08f,.36f,.83f,"48686b");Box(0,3.23f,.31f,length+.25f,.13f,.98f,Brass);break;
            case "BP15":
                Piece(Form.Block,0,3.03f,.33f,length,.18f,1.69f,"82a8a6",0,20);
                for(int k=0;k<(int)(length/3);k++)Piece(Form.Block,-length/2+1.5f+3*k,3.12f,.33f,.13f,.16f,1.74f,Cream,0,20);break;
            case "BP16":{
                float wing=length*.34f;
                foreach(int s in new[]{-1,1}){Beam(new(s*length*.5f,2.22f,.45f),new(s*wing,3.85f,.45f),.36f,.96f,"677969");Beam(new(s*wing,3.85f,.45f),new(0,4.58f,.45f),.36f,.96f,"677969");Beam(new(s*wing,2.24f,.3f),new(s*wing,3.79f,.3f),.18f,.18f,Cream);}Box(0,2.22f,.4f,length,.18f,.55f,Cream);break;}
            case "BP17":Box(0,2.89f,.38f,length+.32f,.21f,1.03f,Cream);for(int k=0;k<3;k++)Box((k-1)*length*.38f,3.01f,.41f,.69f,.61f,.79f,"b78166");break;
            case "BP18":if(!front)for(int j=0;j<3;j++)Piece(Form.Block,(j-1)*length*.28f,2.91f,1.02f,length*.24f,.17f,1.47f,"6c8d82",0,-12);break;
            case "BP19":Box(0,2.97f,.27f,length,.47f,.74f,"859991");Box(0,3.27f,.22f,length*.78f,.31f,.64f,Iron);break;
            case "BP20":if(!front)for(int j=-1;j<=1;j++){float x=j*length*.33f;Bevel(x,2.98f,.35f,2.7f,.57f,1.45f,"9ca89b");RoofFan(x,3.28f,.34f,1.21f);}break;
        }
    }
}
