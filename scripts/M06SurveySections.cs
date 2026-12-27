using Godot;
using System;
using System.Linq;
using System.Collections.Generic;

internal partial class CampusView
{
    private void M06SlabEdge(CampusPoint[] ring,Func<CampusPoint,double,Vector3> at,float scale,bool excavation,string structure)
    {
        foreach(var e in CampusBoundary.Edges(ring)){
            var a=at(e.A,0);var b=at(e.B,0);float depth=excavation?.57f:structure switch{"podium"=>.59f,"tower"=>.46f,"garage"=>.38f,_=>.27f};
            var down=Vector3.Down*scale*depth;
            Beam(a+down*.5f,b+down*.5f,.22f*scale,depth*scale,excavation?"947255":"888d82");
            Beam(a+down*.83f,b+down*.83f,.24f*scale,.065f*scale,excavation?"73573e":"646f69");
        }
    }

    // Scan-line pairs preserve concave perimeters, courtyards and elevator openings.
    private static IEnumerable<(CampusPoint A,CampusPoint B)> M06Runs(CampusPoint[] outer,CampusPoint[][] holes,bool across,int count)
    {
        var edges=new[]{outer}.Concat(holes).SelectMany(CampusBoundary.Edges).ToArray();
        double U(CampusPoint p)=>across?p.X:p.Z;double V(CampusPoint p)=>across?p.Z:p.X;
        double low=outer.Min(V),high=outer.Max(V);
        for(int i=1;i<=count;i++){
            double v=low+i*(high-low)/(count+1);
            var crossings=edges.Where(e=>(V(e.A)>v)!=(V(e.B)>v)).Select(e=>U(e.A)+(U(e.B)-U(e.A))*(v-V(e.A))/(V(e.B)-V(e.A))).Order().ToArray();
            for(int j=1;j<crossings.Length;j+=2){double l=crossings[j-1]+.06,r=crossings[j]-.06;if(r-l<.1)continue;
                yield return across?(new(l,v),new(r,v)):(new(v,l),new(v,r));}
        }
    }

    private void M06Earthworks(CampusPoint[] ring,CampusPoint[][] holes,Func<CampusPoint,double,Vector3> at,float scale)
    {
        foreach(bool across in new[]{true,false})foreach(var run in M06Runs(ring,holes,across,across?3:4)){
            var a=at(run.A,-.54f);var b=at(run.B,-.54f);Vector3 axis=(b-a).Normalized(),normal=axis.Cross(Vector3.Up);
            Beam(a,b,.13f*scale,.54f*scale,"514c41");
            for(int side=-1;side<=1;side+=2){var offset=normal*side*.24f*scale+Vector3.Up*.13f*scale;Beam(a+offset,b+offset,.19f*scale,.066f*scale,"9b7552");}
            int stations=Math.Clamp((int)(a.DistanceTo(b)/(3.2f*scale)),1,10);
            for(int j=0;j<stations;j++){
                var p=a.Lerp(b,(j+.5f)/stations);
                for(int side=-1;side<=1;side+=2){var basePoint=p+normal*side*.12f*scale;Beam(basePoint,basePoint+Vector3.Up*.82f*scale,.042f*scale,.045f*scale,"885b49");}
                Beam(p-normal*.14f*scale+Vector3.Up*.38f*scale,p+normal*.14f*scale+Vector3.Up*.38f*scale,.038f*scale,.038f*scale,"8b6451");
            }
        }
    }

    private void M06FloorFinish(CampusSpacePlan room,CampusPoint[][] wells,Func<CampusPoint,double,Vector3> at,float scale)
    {
        var holes=room.Cutouts.Concat(wells.Where(w=>CampusBoundary.Covers(room.Outline,w))).ToArray();
        bool timber=room.Surface=="timber_floor", tile=room.Surface=="tile";
        string seam=timber?"978468":tile?"aaa99a":room.Surface=="carpet"?"989b89":"a4a396";
        foreach(bool across in new[]{true,false}){
            double span=across?room.Outline.Max(p=>p.Z)-room.Outline.Min(p=>p.Z):room.Outline.Max(p=>p.X)-room.Outline.Min(p=>p.X);
            int n=Math.Clamp((int)(span/(timber&&across?.60:tile?1.4:3.8)),0,_lod==0?3:14);
            foreach(var run in M06Runs(room.Outline,holes,across,n))Beam(at(run.A,.036),at(run.B,.036),.023f*scale,.021f*scale,seam);
        }
    }

    private void M06Door(string kind,float width,float h)
    {
        float jamb=Math.Min(.095f,width*.09f);string trim=kind switch{"fire_door"=>"8f5544","single_door"=>"7b5a42",_=>Iron};
        for(int s=-1;s<=1;s+=2)Box(s*(width-jamb)/2,h*.5f,0,jamb,h,.20f,trim);
        Box(0,h,0,width,.10f,.21f,trim);
        // Leaves rest in their existing reveal, keeping the ground crossing legible.
        var saved=_frame;
        void Leaf(float hinge,float w,int side,float angle,bool glass){
            _frame=saved*At(hinge,0,0,side*angle);float x=side*w/2;
            if(glass){Piece(Form.Pane,x,h*.49f,0,w,h*.88f,.052f,"87aaa9");Box(x,h*.28f,0,w,.065f,.076f,Iron);}
            else {Bevel(x,h*.49f,0,w,h*.90f,.065f,kind=="fire_door"?"a05141":"a77c58");
                Box(x,h*.66f,0,w*.54f,h*.24f,.079f,kind=="fire_door"?"64828a":"b38e67");}
            Box(x,h*.46f,.046f,w*.66f,.055f,.043f,kind=="fire_door"?Cream:Brass);_frame=saved;
        }
        switch(kind){
        case "revolving":
            Disc(0,h+.035f,0,width,.12f,width*.76f,Iron);Disc(0,h*.48f,0,.065f,h*.94f,.065f,Brass);
            for(int i=0;i<3;i++){_frame=saved*At(0,0,0,i*120);Piece(Form.Pane,width*.21f,h*.48f,0,width*.42f,h*.87f,.044f,Glazing);}_frame=saved;break;
        case "sliding":
            Box(0,h+.105f,0,width,.15f,.24f,"788a86");for(int s=-1;s<=1;s+=2){Box(s*width*.36f,h*.49f,0,width*.23f,h*.88f,.08f,"719195");Box(s*width*.27f,h*.49f,0,.043f,h*.89f,.10f,Iron);}break;
        case "double_door":for(int s=-1;s<=1;s+=2)Leaf(-s*width*.41f,width*.41f,s,60,false);break;
        default:Leaf(-width*.40f,width*.69f,1,63,kind=="glass_door");break;
        }
    }

    private void M06LiftDetails(string kind,float w,float d,float h)
    {
        bool freight=kind.StartsWith('G'),observation=kind.StartsWith('O');
        string trim=freight?"a78045":observation?"5d807f":"778985";
        for(int s=-1;s<=1;s+=2){
            Box(s*w*.438f,h*.50f,d*.465f,w*.055f,h*.95f,.08f,trim);
            Box(s*w*.46f,h*.51f,-d*.42f,w*.055f,h*.97f,d*.07f,Iron);
            if(observation){
                Box(s*w*.465f,h*.52f,0,.075f,h*.94f,d*.05f,"47696d");
                for(int tier=1;tier<=2;tier++)Box(s*w*.46f,tier*h/3,0,.085f,.075f,d*.91f,trim);
            }
        }
        if(observation){
            for(int side=-1;side<=1;side+=2) Piece(Form.Pane,side*w*.24f,h*.48f,d*.477f,w*.40f,h*.79f,.052f,"719da4");
            Piece(Form.Wedge,0,h+.29f,0,w*.89f,.48f,d*.84f,"8eb4b3");
        } else if(freight){
            for(int side=-1;side<=1;side+=2)Beam(new(side*w*.43f,h*.13f,d*.49f),new(side*w*.12f,h*.76f,d*.49f),.082f,.077f,"bb955c");
        }
        Box(0,h+.07f,0,w*.83f,.12f,d*.78f,"536361");
        // Machinery in the exposed shaft head: sheave pair, motor and bearing rails.
        for(int s=-1;s<=1;s+=2){Box(s*w*.29f,h+.16f,0,.10f,.14f,d*.67f,trim);
            Piece(Form.Column,s*w*.10f,h+.25f,-d*.09f,.39f,.095f,.39f,trim,0,0,90);}
        Bevel(w*.23f,h+.25f,d*.13f,w*.22f,.26f,d*.24f,freight?"a18354":"718e85");
        if(freight){for(int j=1;j<=4;j++)Box(0,h*j/5,d*.495f,w*.67f,.047f,.024f,"5a6863");}
        Box(w*.40f,h*.49f,d*.50f,w*.066f,h*.22f,.035f,Iron);
        Box(w*.40f,h*.53f,d*.512f,w*.037f,.046f,.018f,Brass);
        Box(0,h*.90f,d*.506f,w*.21f,.085f,.029f,"344c4d");Box(0,h*.90f,d*.519f,w*.12f,.039f,.018f,"a6bc8e");
    }
}
