using Godot;

internal partial class CampusView
{
    // Stack and impeller coordinates are shared with the animated batches.
    private static Vector3 M08Outlet(int tier,int index) => tier switch {
        0 => new(-2.9f+index*.73f,3.75f,-1.36f),
        1 => new(-3.39f+index*.85f,4.64f,-1.53f),
        _ => new(-3.37f+index*.86f,5.72f,-1.42f)
    };
    private static Vector3 M08Intake(int tier,int index,float front) => tier switch {
        0 => new(-3.13f+index*.84f,2.50f,.96f),
        1 => new(-3.32f+index*.96f,3.59f,.98f),
        _ => new(-3.32f+index*.94f,5.80f,front-.95f)
    };
    private static Mesh M08WasherMesh()=>Profile(10,(-.5f,.41f,0),(-.42f,.50f,0),(.18f,.50f,0),(.30f,.36f,0),(.50f,.36f,0));
    private static Mesh M08TankMesh()=>Profile(12,(-.5f,.35f,0),(-.43f,.48f,0),(.34f,.48f,0),(.45f,.40f,0),(.50f,.18f,0));

    private void M08FabCampus(int tier,float depth,int bays,bool snow)
    {
        float front=depth*.5f;
        string frost=snow?"dce7e0":"a7b5a9";
        Box(0,-.18f,0,8.81f,.35f,depth,"858f85");
        if(tier==0) {
            // Pilot line in a small masonry shop with a bank of north lights.
            Bevel(-1.14f,.94f,0,6.35f,2.02f,depth-.15f,"ac7654");
            Box(-1.14f,2.03f,0,6.45f,.18f,depth,"6a7265");
            for(int i=0;i<3;i++) {
                float x=-3.25f+2.07f*i;
                Piece(Form.Wedge,x,2.51f,front-.64f,1.13f,.88f,2.02f,snow?frost:"97745a",90);
                Box(x,1.17f,front-.07f,1.69f,.92f,.12f,"4b655f");
                Box(x,1.17f,front, .12f,.92f,.08f,"baab88");
            }
            M08FluidYard(2.99f,0,2.48f,depth-.14f,1);
        } else if(tier==1) {
            // Parallel cleanroom and lower service aisle joined above the utility trench.
            Bevel(-1.58f,1.51f,0,5.4f,3.15f,depth,"567e82");
            Box(-1.58f,3.11f,0,5.52f,.22f,depth+.04f,frost);
            Bevel(2.9f,.92f,-.61f,2.67f,2.09f,depth-1.39f,"b5ac90");
            M08FluidYard(2.88f,1.99f,2.58f,depth-1.49f,2);
            for(int y=0;y<2;y++) {
                Box(-1.58f,.98f+y*1.28f,front,5.22f,.49f,.16f,"729993");
                Box(-1.58f,.65f+y*1.28f,front+.04f,5.32f,.12f,.22f,Cream);
            }
            M08Transfer(1.46f,2.16f,.49f,1.83f);
        } else {
            // Tall sealed clean block behind a ventilated service podium.
            Bevel(0,.96f,0,8.65f,2.12f,depth,"496869");
            Box(0,2.04f,0,8.80f,.23f,depth+.04f,snow?frost:"afa992");
            Bevel(-1.33f,3.18f,0,5.88f,2.31f,depth-.32f,"c5c7b4");
            Box(-1.33f,4.34f,0,6.01f,.22f,depth-.17f,frost);
            Bevel(-1.46f,4.91f,front-.95f,5.52f,1.09f,1.41f,"617f7d");
            Box(-1.46f,5.49f,front-.95f,5.68f,.16f,1.58f,snow?frost:Cream);
            for(int i=0;i<5;i++) {
                float x=-3.68f+1.17f*i;
                Box(x,3.24f,front-.11f,.96f,1.65f,.16f,"9bafa9");
                Box(x,4.94f,front-.23f,.85f,.41f,.12f,Iron);
            }
            M08FluidYard(3.02f,2.16f,2.42f,depth-.16f,3);
            M08Transfer(1.73f,3.06f,-.40f,1.82f);
        }
        // Exposed collection manifold feeds the scrubbers. At larger scales the return pipe
        // drops over the roof edge and continues across the service bridge to the water skid.
        Vector3 first=M08Outlet(tier,0);
        float manifoldY=first.Y-1.0f;
        float reach=tier==0?1.86f:tier==1?1.19f:1.61f;
        Beam(new(first.X,manifoldY,first.Z-.53f),new(reach,manifoldY,first.Z-.53f),.20f,.20f,"ac8661");
        for(int j=0;j<bays;j++) {
            Vector3 outlet=M08Outlet(tier,j);
            Beam(new(outlet.X,manifoldY,outlet.Z-.53f),new(outlet.X,manifoldY,outlet.Z),.16f,.16f,"a88a66");
        }
        if(tier>0) {
            float skidY=tier==1?2.42f:3.52f;
            Beam(new(reach,manifoldY,first.Z-.53f),new(reach,skidY,first.Z-.53f),.21f,.21f,"aa8a69");
            Beam(new(reach,skidY,first.Z-.53f),new(2.76f,skidY,first.Z-.53f),.18f,.18f,"aa8a69");
        }
        if(tier==2) {
            // Recessed loading vestibule and louvred air return break up the tall service plinth.
            Box(-2.17f,1.14f,front+.02f,2.84f,1.40f,.09f,"81918a");
            Box(-2.17f,1.44f,front+.09f,2.43f,.48f,.08f,"526c6f");
            Box(-2.17f,1.94f,front+.08f,3.11f,.15f,.27f,Cream);
            if(_lod>0) for(int i=0;i<4;i++)Box(4.33f,.65f+i*.27f,.34f,.09f,.11f,2.93f,"84958b");
        }
        if(snow) {
            // Thin windrows sit on the exposed parapets and along the traffic island.
            for(int i=0;i<3;i++) Bevel(-3.52f+i*1.25f,-.21f,front+1.66f,1.34f,.15f,.19f,"d6e3dc");
            float cornice=tier==2?5.60f:tier==1?3.25f:2.16f;
            Bevel(-1.52f,cornice,front-(tier==2?.22f:.12f),5.38f,.10f,.26f,"e6ebe1");
        }
        for(int bay=0;bay<bays;bay++) {
            Vector3 p=M08Outlet(tier,bay), fan=M08Intake(tier,bay,front);
            float diameter=.64f+.065f*tier;
            Custom("m08.washer",M08WasherMesh,p.X,p.Y-.83f,p.Z,diameter,1.59f,diameter,"91a49b");
            Disc(p.X,p.Y-.40f,p.Z,diameter*.80f,.13f,diameter*.80f,"bc8e60");
            Disc(p.X,p.Y-.04f,p.Z,diameter*.86f,.14f,diameter*.86f,Iron);
            Bevel(fan.X,fan.Y-.21f,fan.Z,.83f,.33f,.91f,"84978d");
            Disc(fan.X,fan.Y-.06f,fan.Z,.79f,.09f,.79f,Iron);
        }
        float plaqueX=tier==2?.88f:tier==1?.69f:1.62f;
        float size=.6f+tier*.23f;
        Piece(Form.Column,plaqueX,tier==2?1.32f:1.16f,front+.14f,size,.12f,size,Brass,0,90);
    }

    private void M08Transfer(float x,float y,float z,float width)
    {
        Box(x,y,z,width,.74f,.94f,"4a7277");
        Box(x,y+.42f,z,width+.09f,.13f,1.05f,Cream);
        Box(x,y-.42f,z,width+.09f,.16f,1.04f,Iron);
        if(_lod>0) for(int i=-1;i<=1;i++)Box(x+i*.48f,y,z+.48f,.07f,.73f,.09f,"baaa8a");
    }

    private void M08FluidYard(float x,float baseY,float width,float depth,int rank)
    {
        float half=depth*.5f;
        Box(x,baseY+.07f,0,width,.16f,depth,"626f67");
        for(int side=-1;side<=1;side+=2) {
            Box(x+side*(width/2-.08f),baseY+.25f,0,.15f,.43f,depth,"a39b80");
            Box(x,baseY+.25f,side*(half-.09f),width,.43f,.17f,"a39b80");
        }
        // Gas bottles in containment at the rear; pure water skid and open clarifier at the front.
        for(int i=0;i<rank+1;i++) {
            float tx=x+(i%2-.5f)*.93f, tz=-half+.77f+i/2*1.07f;
            float height=1.53f+.27f*rank;
            Custom("m08.vessel",M08TankMesh,tx,baseY+.18f+height/2,tz,.83f,height,.83f,"cfccb6");
            Disc(tx,baseY+height*.71f,tz,.83f,.18f,.83f,i%2==0?"a47c5e":"688c87");
            Disc(tx,baseY+height+.22f,tz,.26f,.16f,.26f,Iron);
        }
        float waterZ=half-.83f;
        Disc(x,baseY+.51f,waterZ,1.49f,.71f,1.35f,"a2ada0");
        Disc(x,baseY+.88f,waterZ,1.20f,.045f,1.08f,"537e79");
        Box(x,baseY+.96f,waterZ,1.45f,.11f,.13f,"c99c65",20);
        Bevel(x,baseY+.57f,waterZ-1.27f,1.74f,.88f,.77f,"78948b");
        if(_lod>0) for(int i=0;i<3;i++)Piece(Form.Column,x-.50f+i*.50f,baseY+1.02f,waterZ-1.27f,.33f,.74f,.33f,Cream,0,90);
    }
}
