using Godot;
using System;
using System.Linq;

internal partial class CampusView
{
    private void M02SiteEdge(string id,float length,bool front,bool end,bool ground,bool crown)
    {
        // The street facing the camera has no doors in the catalog rectangles. Side entrances stay open.
        if(end)return;
        if(crown && !front) {
            switch(id) {
                case "BP11":
                    Disc(-length*.31f,2.48f,.40f,.36f,2.34f,.36f,"59675f");
                    Disc(-length*.31f,3.69f,.40f,.55f,.14f,.55f,Iron);break;
                case "BP12":
                    Custom("m02.barrel",M02Vault,0,2.58f,.52f,length*.68f,1.48f,1.62f,"728a7c");
                    foreach(int s in new[]{-1,1})Bevel(s*length*.41f,2.94f,.53f,1.12f,.76f,1.12f,"688076");break;
                case "BP14":
                    Custom("m02.hiplight",()=>Profile(4,(-.5f,.50f,0),(.46f,.15f,0),(.5f,.14f,0)),0,3.88f,.24f,length*.61f,1.64f,1.69f,"779d96");break;
                case "BP15":Custom("m02.barrel",M02Vault,0,2.87f,.21f,1.95f,.90f,length*.76f,"89adab",90);break;
                case "BP16":
                    Box(0,4.87f,.42f,1.73f,.78f,.86f,"a28c68");Piece(Form.Wedge,0,5.45f,.42f,2.03f,.49f,1.17f,"788777");break;
                case "BP17":
                    Custom("m02.cornercap",()=>Profile(8,(-.5f,.5f,0),(-.38f,.5f,0),(.5f,.11f,0)),length*.39f,3.66f,.34f,2.31f,1.31f,1.78f,"607a6a");break;
                case "BP19":
                    Bevel(length*.22f,3.66f,.27f,length*.36f,1.12f,1.65f,"71867d");Bevel(length*.28f,4.48f,.27f,length*.21f,.58f,1.24f,"a6b1a1");break;
            }
        }
        if(!ground || !front)return;
        float x=length*.28f;
        switch(id) {
            case "BP11":{
                // Firewood rack beneath the eave and stone pavers on the workshop apron.
                Box(-x,.15f,.78f,2.55f,.28f,1.03f,"776d55");
                for(int k=0;k<5;k++)Piece(Form.Column,-x-.91f+k*.46f,.53f,.83f,.41f,.87f,.41f,k%2==0?"ab7950":"be9262",0,90);
                for(int k=0;k<4;k++)Piece(Form.Column,-x-.69f+k*.46f,.86f,.83f,.41f,.87f,.41f,"a6754e",0,90);
                for(int k=0;k<3;k++)Bevel(x-1.0f+k*.84f,.02f,.81f,.73f,.08f,.95f,"a6a28c");break;}
            case "BP12":{
                Box(0,.025f,.88f,length,.13f,1.76f,"b09b83");
                for(int s=-1;s<=1;s+=2){float px=s*x;Bevel(px,.31f,1.13f,2.0f,.51f,.76f,"976c56");Bevel(px,.67f,1.13f,1.69f,.48f,.62f,"859479");}
                break;}
            case "BP13":{
                // Loading gantry at the end of the track, with a suspended empty chain block.
                float span=Math.Min(8,length*.50f);
                foreach(int s in new[]{-1,1}){Box(-x+s*span*.5f,1.69f,1.49f,.28f,3.38f,.29f,Iron);Beam(new(-x+s*span*.5f,2.4f,1.49f),new(-x+s*(span*.5f-.88f),3.31f,1.49f),.19f,.20f,Brass);}
                Box(-x,3.45f,1.49f,span+.53f,.32f,.42f,Brass);Box(-x+.55f,3.16f,1.49f,.76f,.38f,.49f,Iron);Disc(-x+.55f,2.61f,1.49f,.12f,.85f,.12f,Iron);
                for(int j=0;j<2;j++){float px=x+j*1.57f;Bevel(px,.36f,1.02f,1.32f,.69f,1.07f,"a38864");Box(px,.71f,1.02f,.18f,.09f,1.07f,"79684d");}break;}
            case "BP14":{
                for(int s=-1;s<=1;s+=2){float px=x*s;Bevel(px,.20f,1.02f,length*.30f,.40f,1.46f,"b2b4a3");Box(px,.424f,1.02f,length*.30f-.35f,.05f,1.08f,"759991");}
                break;}
            case "BP15":{
                foreach(int s in new[]{-1,1}){float px=x*s;Bevel(px,.23f,.93f,3.86f,.45f,1.31f,"aeab95");for(int k=-1;k<=1;k++)Piece(Form.Crown,px+k*1.07f,.70f,.93f,1.32f,.84f,1.10f,"869877");}
                break;}
            case "BP16":{
                for(int j=0;j<2;j++){float px=x+j*1.15f;Disc(px,.65f,1.02f,.90f,1.28f,.90f,"a68c67");for(int k=0;k<2;k++)Disc(px,.31f+k*.62f,1.02f,.94f,.12f,.94f,Iron);}
                Box(-x,.27f,.89f,3.30f,.30f,1.30f,Cedar);for(int k=-1;k<=1;k++)Box(-x,.57f,.89f+k*.38f,3.44f,.26f,.33f,"bb956c");break;}
            case "BP17":{
                Box(0,.075f,.83f,length,.15f,1.72f,"b5ad98");for(int s=-1;s<=1;s+=2)Disc(s*length*.39f,.47f,1.46f,.25f,.92f,.25f,Iron);
                Bevel(length*.35f,2.61f,.56f,2.26f,.26f,1.52f,"5c7768");break;}
            case "BP18":{
                for(int s=-1;s<=1;s+=2){float px=s*x;Box(px,.46f,1.13f,3.74f,.19f,.61f,Cedar);for(int k=-1;k<=1;k+=2)Box(px+k*1.41f,.23f,1.13f,.20f,.43f,.45f,Iron);}
                break;}
            case "BP19":{
                // Raised cheeks and lane reflectors mark the garage threshold outside the facade.
                float gate=Math.Min(7,length*.45f);Box(-x,.04f,1.11f,gate,.13f,2.14f,"666e65");
                for(int s=-1;s<=1;s+=2){float px=-x+s*gate*.5f;Box(px,.38f,1.14f,.37f,.76f,2.24f,"abad9c");for(int k=0;k<3;k++)Box(px,.79f,.39f+k*.71f,.36f,.09f,.33f,Brass);}
                for(int s=-1;s<=1;s+=2)Box(-x+s*gate*.22f,.122f,1.10f,.16f,.03f,1.68f,Cream);break;}
            case "BP20":{
                // Outside sampling chambers connect to the service wall at shoulder height.
                for(int s=-1;s<=1;s+=2){float px=x*s;Bevel(px,.16f,1.03f,2.51f,.31f,1.66f,"939e8f");
                    Custom("m02.chamber",()=>Profile(12,(-.5f,.39f,0),(-.39f,.5f,0),(.35f,.5f,0),(.5f,.39f,0)),px,1.18f,1.04f,1.32f,1.77f,1.32f,"a8b4a8");Disc(px,1.27f,1.04f,1.36f,.12f,1.36f,Iron);Beam(new(px,1.96f,1.04f),new(px,1.96f,.18f),.22f,.22f,"869b8d");}
                break;}
        }
    }

    private void M02SpecialPlan(string id,CampusSurveyView survey,Func<CampusPoint,double,Vector3> at) {
        var f=survey.Level;
        float scale=(at(f.Outline[0],1)-at(f.Outline[0],0)).Length();
        if(id=="BP15")foreach(var hole in f.Voids){
            foreach(var edge in CampusBoundary.Edges(hole)){
                var a=at(edge.A,0);var b=at(edge.B,0);
                Beam(a+Vector3.Up*scale*.92f,b+Vector3.Up*scale*.92f,.16f*scale,.15f*scale,"aa7051");
                Beam(a,a+Vector3.Up*scale*.92f,.12f*scale,.12f*scale,Iron);
            }
        }
        if(id=="BP18" && f.Storey==0)foreach(var shade in survey.Awnings){
            var p=shade.Outline;double x0=p.Min(v=>v.X),x1=p.Max(v=>v.X),z0=p.Min(v=>v.Z),z1=p.Max(v=>v.Z);
            // The original canopy deck lies at 2.8m. Mount seams and a rain gutter on its upper face.
            int bays=Math.Max(1,(int)Math.Ceiling((x1-x0)/3.8));
            for(int i=0;i<=bays;i++){double x=x0+(x1-x0)*i/bays;Beam(at(new(x,z0),2.85),at(new(x,z1),2.85),.15f*scale,.12f*scale,"819a86");}
            Beam(at(new(x0,z0),2.76),at(new(x1,z0),2.76),.23f*scale,.26f*scale,"607a67");
        }
    }
}
