using Godot;
using System;

internal partial class CampusView
{
    private void M01Landmark(string id,float w,float d,float top,int wing,CampusBlock block)
    {
        float front=d/2+.14f;
        bool dark(int i)=>i<block.QuietFloors.Length&&block.QuietFloors[i];
        switch(id){
        case "BP01":
            foreach(int side in new[]{-1,1}){
                M01Dormer(side*w*.23f,top+.66f,d*.29f,1.32f,dark(block.Floors-1));
                for(int level=0;level<block.Floors;level++){
                    float y=level*1.87f;
                    for(int bay=0;bay<3;bay++){
                        float x=(bay-1)*w/3+side*w*.123f;
                        Box(x,y+1.0f,front,.26f,1.09f,.14f,"617d6a");
                    }
                    Box(side*(w/2-.08f),y+.93f,front,.16f,1.86f,.18f,Cream);
                }
                Box(side*2.00f,.44f,front+.50f,.14f,.74f,.15f,Cedar);
                Box(side*1.52f,.52f,front+.50f,.92f,.13f,.14f,Cream);
            }
            break;
        case "BP02":
            // A tall false front ends in a central tablet and coping above a lower tar roof.
            foreach(int side in new[]{-1,1}){
                Box(side*w*.39f,top+.51f,front-.11f,w*.22f,.85f,.41f,"a86c53");
                Box(side*w*.39f,top+.97f,front-.11f,w*.24f,.13f,.50f,M01Stone);
                M01Arch(side*w*.32f,2.98f,front,w*.28f,.34f,.21f,M01Stone);
                Box(side*(w*.5f-.16f),.86f,front,.24f,1.72f,.27f,"4f715e");
            }
            Box(0,top+.72f,front-.12f,w*.54f,1.13f,.40f,"aa6950");Box(0,top+.81f,front+.10f,w*.38f,.41f,.07f,M01Stone);
            Box(0,top+1.32f,front-.12f,w*.58f,.15f,.52f,Cream);break;
        case "BP03":
            // A small lean-to makes the domestic garage asymmetrical even at campus scale.
            float annex=w/2+.42f;
            Box(annex,.64f,-.41f,.93f,1.28f,d*.70f,"889984");
            Piece(Form.Block,annex,1.43f,-.41f,1.20f,.19f,d*.77f,"718071",0,0,-15);
            Box(annex,.60f,d*.28f,.58f,1.08f,.09f,"826f58");
            for(int j=-1;j<=1;j++)Box(j*w*.27f,top+.31f,front,.09f,.45f,.10f,Cream);
            Box(0,top+.13f,front,w*.95f,.13f,.16f,Cream);break;
        case "BP04":
            M01Tank(w*.25f,top+.22f,-d*.17f,1.13f);
            for(int level=0;level<block.Floors;level++)for(int j=-2;j<=2;j++)
                M01Arch(j*w/5,level*1.87f+1.42f,front,w*.15f,.24f,.21f,"c19576");
            M01Copings(top+.49f,w,d,"c7aa88");break;
        case "BP05":
            M01CoolingPlant(w*.20f,top+.84f,0,1.10f);
            foreach(int side in new[]{-1,1}){
                Box(side*(w/2+.09f),top*.51f,-d*.25f,.25f,top*.98f,1.43f,"879387");
                for(int row=0;row<5;row++)Box(side*(w/2+.27f),.46f+row*.58f,-d*.25f,.12f,.17f,1.17f,Iron);
            }
            Box(-w*.28f,top*.72f,front+.08f,w*.25f,.27f,.52f,M01Sage);break;
        case "BP06":
            // Service bay with folded lifting jib and a freestanding tyre rack.
            Box(w*.42f,1.70f,front,.18f,3.40f,.22f,Iron);Box(w*.30f,3.33f,front,w*.28f,.18f,.25f,Brass);
            Beam(new(w*.42f,2.67f,front),new(w*.21f,3.27f,front),.13f,.16f,Brass);
            Box(w*.19f,2.99f,front,.06f,.59f,.07f,Iron);
            foreach(int side in new[]{-1,1})Box(side*w*.41f,1.64f,front+.28f,.14f,.37f,.14f,Cream);
            foreach(float y in new[]{.14f,.41f,.68f})Disc(-w*.42f,y,front+.30f,.76f,.25f,.76f,"484d49");break;
        case "BP07":
            M01ClockTower(0,top+.36f,0,1.14f);
            for(int j=-1;j<=1;j++){
                float x=j*w*.285f;M01Arch(x,1.27f,front+.04f,w*.29f,.54f,.37f,M01Stone);
                Box(x,1.77f,front+.13f,.23f,.24f,.41f,Cream);
            }
            break;
        case "BP08":
            Box(-w*.39f,1.57f,-d*.34f,.66f,3.14f,.67f,"975e48");
            Box(-w*.39f,3.45f,-d*.34f,.51f,.73f,.51f,"9e6850");Box(-w*.39f,3.86f,-d*.34f,.67f,.14f,.67f,"6c6253");
            Box(w*.25f,.82f,front,1.64f,1.57f,.23f,"966d4e");
            Beam(new(w*.25f-.70f,.15f,front+.15f),new(w*.25f+.70f,1.5f,front+.15f),.105f,.09f,Iron);
            Box(w*.15f,1.69f,front,3.43f,.14f,.28f,Iron);break;
        case "BP09":
            // Read as one occupied strip of an office block, with a rooftop mechanical screen.
            Box(-w*.27f,top+.45f,-d*.12f,w*.33f,.81f,d*.49f,"65767a");
            for(int j=0;j<3;j++)Box(-w*.27f,top+.22f+j*.23f,d*.14f,w*.35f,.09f,.18f,"b09c7b");
            for(int j=-3;j<=3;j++)Box(j*w*.14f,top*.5f,front,.10f,top,.21f,"a88f6d");
            Box(0,top*.27f,front,w,.22f,.15f,"46585d");break;
        case "BP10":
            if(wing==0){
                for(int j=-1;j<=1;j++)Box(j*w*.27f+.11f,top+.52f,.1f,.14f,.75f,d*.60f,M01Stone);
                Box(0,top+.88f,.10f,w*.69f,.18f,d*.61f,M01Sage);
                Box(-w*.35f,top+.17f,front,.67f,.53f,.39f,M01Sage);
            }else if(wing==1){M01CoolingPlant(0,top+.67f,0,.85f);}
            else{for(int j=-1;j<=1;j++)Box(j*w*.28f,1.06f,front,.18f,2.15f,.27f,Cedar);}
            break;
        }
    }
}
