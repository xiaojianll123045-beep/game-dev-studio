using Godot;
using System;

internal partial class CampusView
{
    private int M07Decade => Math.Clamp((_snapshot.BuiltYear - 1970) / 10, 0, 5);
    private static readonly string[] M07RoofMetal = ["984c34","b08748","667b8c","48656a","829381","35464b"];
    private static readonly string[] M07Concrete = ["a18a72","b8a388","aaa8a1","9aa7a4","bfb6a4","819390"];
    private static readonly string[] M07Enamel = ["aa6039","526e53","657791","557a85","ac8056","466e70"];

    private void M07GarageFitout(float w,float d,float door,float face,float width,float eave,float ridge,float cover)
    {
        int era=M07Decade;
        string enamel=M07Enamel[era];
        float front=face+.12f;
        // The moving leaf always fills the original opening. Era changes the joinery, not the opening.
        Box(door,1.13f,front,width,2.12f,.055f,enamel);
        switch(era){
            case 0:
                for(int slat=0;slat<10;slat++)Box(door+width*((slat+.5f)/10-.5f),1.13f,front+.04f,width*.092f,2.08f,.045f,slat%3==0?"a66b43":"936244");
                for(int side=-1;side<=1;side+=2){
                    float end=door+side*width*.46f;
                    Beam(new(end,.20f,front+.09f),new(door,1.79f,front+.09f),.12f,.075f,"d4ab75");
                }
                Box(door,1.88f,front+.08f,width,.16f,.07f,"d4ab75");break;
            case 1:
                for(int row=0;row<4;row++)for(int col=0;col<3;col++){
                    float x=door+width*(col-1)/3,y=.39f+row*.48f;
                    Bevel(x,y,front+.045f,width*.30f,.40f,.07f,"adc0a1");
                    Box(x,y,front+.09f,width*.24f,.25f,.045f,row==3?"56746b":"83987d");
                }break;
            case 2:
                for(int i=0;i<12;i++)Box(door,.18f+i*.17f,front+.04f,width,.14f,.06f,i is 7 or 8?"a06051":i==9?Cream:"8092a4");
                Box(door,2.28f,front+.06f,width+.17f,.30f,.27f,"465663");break;
            case 3:
                for(int row=0;row<4;row++){
                    Box(door,.40f+row*.50f,front+.04f,width-.06f,.45f,.07f,"9daaa2");
                    for(int col=-1;col<=1;col++)Bevel(door+col*width*.32f,.40f+row*.50f,front+.09f,width*.26f,.26f,.045f,row==3?"446b75":"b9c1b6");
                }break;
            case 4:
                for(int row=0;row<8;row++)Box(door,.23f+row*.255f,front+.04f,width-.05f,.224f,.07f,row%3==0?"a47a53":"bf9466");
                Box(door-width*.32f,1.17f,front+.09f,.30f,1.75f,.04f,Iron);
                for(int i=0;i<4;i++)Box(door-width*.32f,.51f+i*.43f,front+.12f,.21f,.32f,.035f,"91b0a6");break;
            default:
                for(int row=0;row<3;row++)for(int col=-1;col<=1;col++){
                    float x=door+col*width*.33f,y=.49f+row*.68f;
                    Piece(Form.Pane,x,y,front+.06f,width*.305f,.61f,.07f,row==0?"516d70":"8fafac");
                }break;
        }
        Box(door,.59f,front+.15f,.34f,.055f,.065f,Iron);
        float pitch=Mathf.RadToDeg(Mathf.Atan2(ridge-eave,w*.5f));
        for(int side=-1;side<=1;side+=2){
            float x=w*.5f+side*w*.25f, y=(ridge+eave)*.5f+.14f;
            float slope=new Vector2(w*.5f,ridge-eave).Length();
            for(int i=0;i<4;i++)Piece(Form.Block,x,y,cover*(i+.3f)/4,slope,.055f,.044f,M07RoofMetal[era],0,0,-side*pitch);
            if(era==5){
                Piece(Form.Block,x,y+.035f,cover*.50f,slope*.77f,.065f,cover*.74f,"374f62",0,0,-side*pitch);
                for(int k=-1;k<=1;k++)Box(x+k*.50f,y+.09f-side*k*.50f*Mathf.Tan(Mathf.DegToRad(pitch)),cover*.5f,.025f,.028f,cover*.72f,"92a6a9");
            }
        }
        // Paint and wear sit flush with the slab, away from the hit layer.
        if(era==1 || era==4){
            for(int i=0;i<8;i++)for(int j=0;j<3;j++)Box((i+.5f)*w/8,.069f,d-(j+.5f)*.48f,w/8-.018f,.009f,.465f,(i+j)%2==0?(era==1?"ac8058":"99a79a"):Cream);
        }else if(era==3 || era==5){
            for(int side=-1;side<=1;side+=2)Box(door+side*width*.44f,.071f,d*.59f,.089f,.012f,d*.74f,era==3?"d6ae65":"b3c6ad");
            Box(door,.073f,d*.94f,width*.91f,.012f,.10f,era==3?"d6ae65":"b3c6ad");
        }else{
            for(int i=0;i<4;i++)Disc(1.15f+.13f*i,.069f,d*.65f+i*.13f,.48f-i*.056f,.007f,.29f,"8b8171");
        }
        M07GarageLight(w,d,eave,era);
        M07WallEquipment(w,d,era,enamel);
    }

    private void M07GarageLight(float w,float d,float eave,int era)
    {
        float z=d*.55f;
        if(era is 0 or 1){
            for(int i=0;i<2;i++){
                float x=w*(.21f+i*.58f);
                Disc(x,eave-.18f,z,.032f,.36f,.032f,Iron);
                Custom("m07.enamelShade",()=>Profile(12,(-.5f,.5f,0),(-.38f,.5f,0),(.37f,.23f,0),(.5f,.17f,0)),x,eave-.44f,z,.59f,.25f,.59f,era==0?"496957":"c18c51");
                Disc(x,eave-.57f,z,.52f,.027f,.52f,"f5d9a1");
            }
        }else{
            float span=era==5?w*.75f:w*.50f;
            Box(w/2,eave-.30f,z,span,.12f,.27f,era==2?Cream:Iron);
            for(int j=-1;j<=1;j+=2)Box(w/2,eave-.37f,z+.085f*j,span-.10f,.05f,.05f,"f7e5bb");
            if(era==5)for(int end=-1;end<=1;end+=2)Box(w/2+end*span*.49f,eave-.34f,z-.41f,.08f,.075f,.88f,"d8e4d1");
        }
    }

    private void M07WallEquipment(float w,float d,int era,string enamel)
    {
        // End-of-bay fittings hung close to the left wall; free floor remains continuous.
        float z=d*.89f;
        Bevel(.22f,.70f,z,.38f,1.24f,.81f,era<2?"b7c2a0":era<4?Cream:"85978e");
        if(era is 1 or 3){
            Piece(Form.Column,.43f,.70f,z,.53f,.07f,.53f,Iron,0,0,90);
            Piece(Form.Lens,.473f,.70f,z,.39f,.04f,.39f,"779895",0,0,90);
            Box(.43f,1.16f,z,.04f,.095f,.66f,enamel);
        }else{
            Box(.423f,.97f,z,.035f,.033f,.72f,Iron);
            Bevel(.46f,.80f,z-.24f,.057f,.23f,.045f,Brass);
        }
        float window=w*.245f;
        if(era<2){
            for(int i=-1;i<=1;i+=2)Box(window+i*.96f,1.57f,.40f,.23f,1.18f,.07f,enamel);
        }else if(era>=4){
            for(int i=0;i<4;i++)Piece(Form.Block,window,1.78f+i*.12f,.48f,1.72f,.06f,.13f,"afb8ac",0,-19);
        }
        // A shallow wall-hung bicycle, with an open polygonal rim rather than solid discs.
        float bx=.22f,bz=d*.83f,by=1.87f;
        Vector3 back=new(bx,by,bz-.51f),front=new(bx,by,bz+.51f),crank=new(bx,by-.05f,bz-.07f),seat=new(bx,by+.38f,bz-.20f),head=new(bx,by+.33f,bz+.32f);
        foreach(var hub in new[]{back,front}){
            Custom("m07.tyre",()=>new TorusMesh{InnerRadius=.38f,OuterRadius=.5f,Rings=16,RingSegments=6},hub.X,hub.Y,hub.Z,.61f,.61f,.61f,Iron,0,0,90);
            if(_lod==2)for(int i=0;i<3;i++)Piece(Form.Block,bx,by,hub.Z,.025f,.52f,.022f,"b7b6a2",0,i*60);
        }
        foreach(var link in new[]{(back,seat),(seat,crank),(crank,back),(crank,head),(head,seat),(head,front)})Beam(link.Item1,link.Item2,.056f,.056f,era<3?"d19a55":"65a2a1");
        Box(bx,seat.Y+.045f,seat.Z,.11f,.075f,.23f,Iron);
        Beam(head,head+new Vector3(0,.19f,-.025f),.045f,.045f,Iron);
        Box(bx+.06f,head.Y+.2f,head.Z,.23f,.04f,.065f,Iron);
        if(_lod<2)return;
        float strip=d*.57f;
        Box(.19f,1.13f,strip,.08f,.10f,.49f,Cream);
        for(int i=0;i<3;i++)Box(.236f,1.13f,strip-.15f+i*.15f,.022f,.05f,.06f,Iron);
        for(int k=0;k<2;k++){
            float cz=d*.23f+k*.46f;
            Box(.18f,1.84f,cz,.32f,.07f,.45f,Cedar);
            Bevel(.19f,2.02f,cz,.31f,.29f,.42f,"bb9568");Box(.195f,2.175f,cz,.32f,.015f,.08f,"d6b787");
        }
    }
}
