using Godot;

internal partial class CampusView
{
    private static Mesh M08TowerMesh()=>Profile(12,(-.5f,.50f,0),(-.34f,.47f,0),(.14f,.31f,0),(.36f,.32f,0),(.50f,.39f,0));

    private void M08UtilityHall(int hall,int year,bool snow)
    {
        string cap=snow?"dde4d6":"a6b9b0";
        string trim=hall%2==0?"b79668":"92a699";
        // Reserve the front third of each parcel for its emergency plant and guard post.
        Box(0,-.13f,0,4.17f,.37f,7.36f,"7b8578");
        Bevel(0,1.39f,-.98f,4.06f,2.89f,5.25f,"4c6870");
        Box(0,2.89f,-.98f,4.19f,.18f,5.39f,cap);
        Box(0,2.58f,1.65f,4.01f,.20f,.14f,trim);
        for(int i=0;i<3;i++) {
            float z=-2.77f+i*1.65f;
            Box(2.03f,1.42f,z,.13f,1.94f,1.37f,"789797");
            if(_lod==2) Box(2.11f,1.46f,z,.10f,.11f,1.41f,Iron);
        }
        if(year<2005) {
            // Long banks of packaged air handlers with paired axial inlets.
            for(int i=0;i<2;i++) {
                float x=-.95f+i*1.9f;
                Bevel(x,3.40f,-.94f,1.59f,.88f,4.65f,"899884");
                for(int j=-1;j<=1;j++) {
                    Disc(x,3.91f,-.95f+j*1.42f,1.19f,.15f,1.19f,Iron);
                    if(_lod>0) Box(x,4.0f,-.95f+j*1.42f,1.02f,.075f,.25f,"a5b09f",j*25+hall*15);
                }
            }
        } else {
            for(int j=0;j<2;j++) {
                float x=year>=2020?-.74f:0,z=-2.27f+j*2.6f;
                Bevel(x,3.18f,z,1.99f,.48f,2.06f,"637a74");
                Custom("m08.coolingtower",M08TowerMesh,x,4.12f,z,1.93f,1.83f,1.93f,"a6b5a6");
                Disc(x,5.04f,z,1.52f,.11f,1.52f,Cream);
                Disc(x,5.11f,z,1.17f,.06f,1.17f,Iron);
                Box(x,5.16f,z,.97f,.07f,.20f,"96a59b",j*40+hall*22);
            }
            if(year>=2020) {
                // Coolant distribution unit alongside the two evaporative cells.
                Bevel(1.03f,3.44f,-.99f,1.38f,.96f,4.66f,"577577");
                for(int i=0;i<2;i++) {
                    float x=.77f+i*.53f;
                    Piece(Form.Column,x,4.09f,-1.02f,.24f,3.87f,.24f,i==0?"ba8667":"799fa5",0,90);
                    for(int end=-1;end<=1;end+=2)Disc(x,3.91f,-1.02f+end*1.93f,.23f,.41f,.23f,Iron);
                }
            }
        }
        M08Generator();
        // Kiosk and boom mark the secure end; both stay inside the footprint.
        Bevel(1.43f,.70f,2.91f,.95f,1.42f,1.18f,"aeaa8c");
        Box(1.43f,1.00f,3.51f,.78f,.50f,.07f,"516e71");
        Box(1.92f,1.0f,2.91f,.06f,.50f,.92f,"516e71");
        Box(1.43f,1.47f,2.91f,1.13f,.15f,1.35f,Iron);
        Box(.70f,.56f,3.50f,.15f,.99f,.15f,trim);
        Box(.11f,.94f,3.50f,1.19f,.10f,.11f,Cream);
    }

    private void M08Generator()
    {
        Bevel(-.86f,.23f,2.61f,2.07f,.36f,1.84f,Iron);
        Bevel(-.87f,.91f,2.41f,1.89f,1.10f,1.22f,"8c977c");
        Box(-1.15f,.91f,3.04f,.94f,.77f,.08f,Iron);
        if(_lod>0)for(int i=0;i<3;i++)Box(-1.15f,.68f+i*.23f,3.10f,.84f,.08f,.08f,"a5b09a");
        Piece(Form.Column,-.89f,.49f,3.34f,.41f,1.71f,.41f,"b6a07c",0,0,90);
        Disc(-1.43f,1.76f,2.20f,.17f,.85f,.17f,Iron);
        Disc(-1.43f,2.18f,2.20f,.29f,.10f,.29f,"8c8876");
    }

    private void M08Fence(float x,float z,float width,float depth,float height)
    {
        for(int sign=-1;sign<=1;sign+=2) {
            float side=x+sign*width/2,end=z+sign*depth/2;
            for(int k=-1;k<=1;k++)Box(side,height*.50f,z+k*depth/2,.08f,height,.08f,Iron);
            for(int i=1;i<=2;i++) {
                Box(side,height*i*.46f,z,.07f,.06f,depth,Iron);
                Box(x,height*i*.46f,end,width,.06f,.07f,Iron);
            }
        }
    }

    private void M08Switchyard()
    {
        // Open disconnects and an interrupted bus identify a hall still awaiting grid capacity.
        M08Fence(0,0,3.90f,6.96f,1.06f);
        Box(0,3.12f,1.48f,3.69f,.20f,.26f,"967b5c");
        for(int i=-1;i<=1;i++) {
            float x=i*1.10f;
            Disc(x,2.88f,1.47f,.23f,.47f,.23f,"968b70");
            Beam(new(x,2.65f,1.47f),new(x,2.32f,.84f),.12f,.12f,Cream);
        }
        Box(0,1.55f,3.40f,1.43f,.55f,.12f,"bc8750");
        if(_lod>0)for(int i=-1;i<=1;i++)Piece(Form.Block,i*.45f,1.55f,3.48f,.17f,.53f,.055f,Iron,0,0,-26);
    }

    private void M08DispatchHall(float width,int bays)
    {
        Box(0,-.14f,0,width,.34f,3.55f,"777d70");
        Bevel(0,1.10f,-.61f,width,2.69f,2.17f,"ac9f84");
        Box(0,2.48f,-.61f,width+.13f,.19f,2.28f,Iron);
        // Roof-mounted north-light bays, with glass faces and a projecting loading canopy.
        for(int i=0;i<bays;i++) {
            float x=(i-(bays-1)/2f)*1.44f;
            Piece(Form.Wedge,x,2.89f,-.65f,1.84f,.74f,1.42f,"8a9f96",90);
            Box(x+.65f,2.67f,-.64f,.095f,.35f,1.78f,"55787a");
        }
        Box(0,2.12f,.92f,width-.46f,.16f,1.09f,"9e754e");
        Box(0,.33f,.82f,width-.39f,.52f,1.08f,"8c8877");
        for(int i=0;i<bays;i++) {
            float x=(i-(bays-1)/2f)*1.44f;
            var before=_frame; _frame *= At(0,0,-1.24f); M08Dock(x); _frame=before;
            for(int side=-1;side<=1;side+=2) {
                Box(x+side*.57f,.09f,1.53f,.09f,.07f,.5f,"d3b483");
                Box(x+side*.52f,.45f,1.37f,.14f,.34f,.14f,Iron);
            }
        }
        // A parked electric tug sits sideways in the end bay with its fork under a pallet.
        float tug=-width/2+.77f;
        Bevel(tug,.67f,.98f,.96f,.24f,.59f,"485753");
        Bevel(tug-.22f,.92f,.98f,.53f,.37f,.57f,"b98851");
        Box(tug+.12f,1.11f,.98f,.17f,.23f,.40f,Iron);
        Box(tug+.43f,1.20f,.98f,.11f,.97f,.49f,Iron);
        for(int fork=-1;fork<=1;fork+=2)Box(tug+.65f,.72f,.98f+fork*.17f,.52f,.08f,.09f,Iron);
        float stack=width/2-.64f;
        for(int i=0;i<2;i++) {
            Box(stack,.65f+i*.51f,1.03f,.93f,.13f,.69f,"986f49");
            Bevel(stack,.90f+i*.51f,1.03f,.83f,.42f,.64f,"c2ad84");
            Box(stack,.91f+i*.51f,1.03f,.11f,.44f,.67f,"8c8a71");
        }
        for(int end=-1;end<=1;end+=2)Box(end*(width/2-.24f),1.30f,1.31f,.15f,1.63f,.15f,"a6835c");
    }
}
