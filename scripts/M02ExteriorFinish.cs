using Godot;
using System;

internal partial class CampusView
{
    // Front and rear of the monitor have the same elliptical barrel section. Flutes are separate ribs.
    private static Mesh M02Vault() => M02Prism([new(-.5f,0),new(.5f,0),new(.46f,.39f),new(.32f,.79f),new(.12f,1),new(-.12f,1),new(-.32f,.79f),new(-.46f,.39f)]);

    private void M02ExteriorFinish(string id,CampusBlock block,float w,float d,float h) {
        float front=d*.5f+.11f;
        switch(id) {
            case "BP11":{
                // A rural work shed with a lean-to bench under translucent corrugated panels.
                Box(-w*.5f-.47f,.70f,-.44f,.88f,.20f,3.30f,Cedar);
                foreach(int s in new[]{-1,1}){Box(-w*.5f-.82f,.8f,-.44f+s*1.60f,.13f,1.57f,.16f,"776849");}
                Piece(Form.Block,-w*.5f-.49f,1.66f,-.44f,1.09f,.14f,3.65f,"9eafa0",0,0,12);
                Box(-1.48f,h+.78f,-.86f,1.9f,.27f,1.39f,"506a62");
                Piece(Form.Block,-1.47f,h+.98f,-.86f,1.73f,.10f,1.20f,"a0bfb1",0,0,-7);
                for(int j=-1;j<=1;j++)Box(-1.48f+j*.50f,h+1,-.86f,.065f,.06f,1.25f,"61796b");
                for(int k=-2;k<=2;k++)Piece(Form.Block,0,h+.56f,k*1.11f,w+.54f,.08f,.08f,"78877a",0,0,-7);
                Disc(2.0f,h+.92f,-1.42f,.39f,1.57f,.39f,"60685d");Disc(2.0f,h+1.75f,-1.42f,.58f,.13f,.58f,Iron);
                Box(0,.06f,front+.23f,w-.24f,.12f,.59f,"b29f83");break;}
            case "BP12":{
                // Soundstage behind the street facade: a barrel vault with three acoustic monitor cowls.
                float width=w*.63f;Custom("m02.barrel",M02Vault,-.60f,h+.13f,-.32f,width,1.21f,d-.86f,"74877b");
                for(int i=-1;i<=1;i++){float z=-.32f+i*1.62f;Custom("m02.barrel",M02Vault,-.6f,h+.14f,z,width+.09f,1.29f,.10f,"ad9a79");}
                for(int i=0;i<3;i++){float z=-1.55f+i*1.25f;Bevel(2.55f,h+.40f,z,1.05f,.53f,.80f,"667b73");Box(2.55f,h+.65f,z,.88f,.12f,.62f,"a4a996");}
                foreach(int s in new[]{-1,1}){Box(s*3.20f,.99f,front+.08f,.41f,1.98f,.46f,"ac785f");Bevel(s*3.20f,1.63f,front+.35f,.30f,.46f,.24f,"dec69b");}
                for(int j=0;j<3;j++)Bevel(0,1.86f+j*.14f,front+.24f,5.65f-j*.50f,.14f,.92f-j*.16f,j==1?Cream:"546b5f");break;}
            case "BP13":{
                // Yellow runway gantry continues through the service elevation to the loading hood.
                Box(-1.34f,2.27f,front+.28f,4.7f,.30f,.65f,"ba8a48");
                for(int side=-1;side<=1;side+=2){float x=-1.34f+side*2.12f;Box(x,1.09f,front+.32f,.22f,2.18f,.22f,Iron);Beam(new(x,1.64f,front+.32f),new(x-side*.63f,2.17f,front+.32f),.13f,.13f,Brass);}
                Box(w*.5f+.14f,2.31f,0,.36f,.26f,d-.2f,Brass);
                foreach(int j in new[]{-1,1}){float z=j*1.77f;Bevel(w*.5f+.11f,1.06f,z,.36f,2.12f,.44f,"88998f");}
                Box(2.62f,h+.41f,1.10f,.51f,1.11f,.48f,Iron);Box(2.62f,h+1.02f,1.10f,.70f,.15f,.63f,"b3b9a7");break;}
            case "BP14":{
                // A bronze-framed pyramidal greenhouse sits on an octagonal mechanical crown.
                Custom("m02.crown8",()=>Profile(8,(-.5f,.50f,0),(.02f,.50f,0),(.5f,.33f,0)),0,h+.97f,0,w-.54f,.89f,d-.54f,"627f7e");
                Custom("m02.hiplight",()=>Profile(4,(-.5f,.50f,0),(.46f,.15f,0),(.5f,.14f,0)),0,h+1.91f,0,w*.71f,1.14f,d*.71f,"82a8a1");
                for(int sx=-1;sx<=1;sx+=2)for(int sz=-1;sz<=1;sz+=2)Beam(new(sx*w*.355f,h+1.34f,sz*d*.355f),new(sx*w*.103f,h+2.46f,sz*d*.103f),.095f,.095f,"c2a478");
                for(int s=-1;s<=1;s+=2){Disc(s*1.52f,.89f,front+.26f,.21f,1.78f,.21f,Brass);}
                Bevel(0,.10f,front+.21f,3.9f,.19f,.80f,"aea998");break;}
            case "BP15":{
                // An atrium forms a raised longitudinal volume between the lower side galleries.
                Box(0,h+.49f,-.04f,w-.42f,.89f,1.96f,"567c7f");
                Custom("m02.barrel",M02Vault,0,h+.91f,-.04f,2.27f,.93f,w-.25f,"83a9a6",90);
                for(int j=-3;j<=3;j++)Custom("m02.barrel",M02Vault,j*1.09f,h+.92f,-.04f,2.33f,.99f,.10f,Cream,90);
                foreach(int side in new[]{-1,1}){Box(0,h+.13f,side*1.95f,w-.38f,.22f,.89f,"839780");Box(0,h+.25f,side*1.95f,w-.62f,.10f,.64f,"92a084");}
                // A glazed entrance frame echoes the larger gable without inventing another bridge.
                Piece(Form.Wedge,block.Building%2==0?1.60f:-1.60f,2.04f,front+.19f,.95f,.64f,2.15f,"80a9a2",90);break;}
            case "BP16":{
                // Expose the timber loft end below the standing-seam roof edge.
                Custom("m02.gambrel",()=>M02Prism([new(-.5f,0),new(.5f,0),new(.34f,.70f),new(0,1),new(-.34f,.70f)]),0,h+.08f,front+.085f,w-.16f,1.48f,.17f,"a45b43");
                Box(0,h+.73f,front+.20f,1.45f,1.02f,.12f,Cream);Box(0,h+.73f,front+.27f,1.20f,.79f,.09f,"775842");
                Beam(new(-.52f,h+.41f,front+.33f),new(.52f,h+1.07f,front+.33f),.10f,.10f,Cream);
                for(int k=-2;k<=2;k++) {float z=k*d*.205f;foreach(int s in new[]{-1,1}){Beam(new(s*(w+.45f)*.5f,h+.1f,z),new(s*(w+.45f)*.34f,h+1.27f,z),.07f,.10f,"849183");Beam(new(s*(w+.45f)*.34f,h+1.27f,z),new(0,h+1.76f,z),.07f,.10f,"849183");}}
                break;}
            case "BP17":{
                // The corner bay becomes a polygonal turret above a narrow row-house facade.
                float x=w*.32f,z=front-.49f;
                Custom("m02.bay",()=>Profile(8,(-.5f,.48f,0),(.5f,.48f,0)),x,h+.38f,z,1.95f,.80f,1.88f,"ac795f");
                Custom("m02.cornercap",()=>Profile(8,(-.5f,.5f,0),(-.38f,.5f,0),(.5f,.11f,0)),x,h+1.23f,z,2.28f,1.02f,2.18f,"5e796a");Disc(x,h+1.84f,z,.13f,.32f,.13f,Brass);
                for(int j=0;j<3;j++){float px=-w*.39f+j*.85f;Box(px,h+.36f,-d*.43f,.34f,.70f,.39f,"9c6c52");Disc(px,h+.83f,-d*.43f,.26f,.27f,.26f,"b58b70");}
                break;}
            case "BP18":{
                // Fold the fly roof toward its central box gutter. The shaded verandah remains open.
                for(int s=-1;s<=1;s+=2){float z=s*d*.29f;Piece(Form.Block,0,h+.65f,z,w+.84f,.16f,d*.67f,"a5b79c",0,s*-12);Box(0,h+.93f,s*(d*.61f),w+.84f,.20f,.15f,"72846b");}
                Box(0,h+.48f,0,w+.85f,.18f,.32f,Iron);
                for(int j=-2;j<=2;j++)Piece(Form.Block,j*w*.187f,h+.86f,-1.15f,w*.16f,.09f,1.53f,"67887d",0,12);
                Box(0,.04f,front+.30f,w+.21f,.16f,.90f,"be9a6b");break;}
            case "BP19":{
                // Broad parking podium, a staggered penthouse and a spine break up the tall shaft.
                float pw=w+1.46f,pd=d+.48f;
                Box(0,1.89f,0,pw,3.65f,pd,"8c9991");
                for(int i=0;i<2;i++) {float y=.72f+i*1.68f;Box(0,y,pd*.50f+.05f,pw-.34f,.98f,.16f,"455b5a");Box(w*.5f+.77f,y,0,.13f,.82f,pd-.45f,"586c63");
                    for(int j=-2;j<=2;j++)Box(j*pw*.195f,y,pd*.5f+.14f,.18f,1.06f,.19f,"a6afa0");}
                Box(0,3.78f,0,pw+.24f,.27f,pd+.22f,Cream);
                Box(-1.47f,.74f,pd*.5f+.19f,2.83f,1.45f,.30f,Iron);Box(-1.47f,1.51f,pd*.5f+.27f,3.04f,.16f,.48f,Brass);
                // The enclosed stair returns to the garage podium. Its three setbacks remain legible at campus scale.
                float stair=w*.5f+.30f;
                Box(stair,h*.29f,-.77f,1.14f,h*.58f,2.30f,"84978a");
                Box(stair-.16f,h*.69f,-.77f,.82f,h*.22f,1.84f,"92a292");
                Bevel(stair-.28f,h*.84f,-.77f,.56f,h*.08f,1.37f,"aab4a3");
                for(int i=3;i<block.Floors*.58f;i+=2)Box(stair+.58f,i*1.87f,-.77f,.10f,.41f,1.62f,"5a726a");
                Bevel(-.72f,h+1.63f,-.32f,w*.6f,1.18f,d*.62f,"657e79");Box(-1.22f,h+2.56f,-.65f,w*.33f,.83f,d*.35f,"94a197");break;}
            case "BP20":{
                // Chamber exhaust manifolds gather on the service side and return at roof level.
                float x=w*.5f+.13f;
                foreach(int s in new[]{-1,1}) {float z=s*1.46f;Disc(x,h*.50f,z,.36f,h+.32f,.36f,s<0?"a68768":"78958a");for(int i=0;i<block.Floors;i++)Disc(x,i*1.87f+1.45f,z,.49f,.14f,.49f,Iron);Beam(new(x,h+.18f,z),new(w*.27f,h+.56f,z),.29f,.31f,"8c9d8e");}
                Custom("m02.chamber",()=>Profile(12,(-.5f,.39f,0),(-.39f,.5f,0),(.35f,.5f,0),(.5f,.39f,0)),0,h+.86f,1.02f,1.60f,1.61f,1.60f,"acafa0");Disc(0,h+1.72f,1.02f,.74f,.16f,.74f,Iron);
                Box(-1.81f,1.19f,front+.15f,2.63f,2.12f,.30f,"637c74");Bevel(-1.81f,1.12f,front+.34f,1.94f,1.63f,.14f,"8a9a8d");Box(-1.81f,2.33f,front+.29f,2.99f,.19f,.58f,"88987e");break;}
        }
    }
}
