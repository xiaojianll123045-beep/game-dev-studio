using Godot;

internal partial class CampusView
{
    private void M08Dock(float x)
    {
        Box(x,1.12f,1.68f,1.32f,1.95f,.13f,Iron);
        Box(x,1.25f,1.76f,1.05f,1.49f,.06f,"899b96");
        Box(x,2.13f,1.7f,1.4f,.13f,.32f,"c39560");
        Box(x,.32f,1.69f,1.18f,.20f,.24f,"536666");
        if(_lod>0) {
            Box(x,1.57f,1.80f,.85f,.22f,.05f,"405d63");
            for(int j=0;j<3;j++) Box(x,.71f+j*.23f,1.8f,.96f,.045f,.04f,"657a79");
        }
    }

    private void M08Lab(CampusRenderSnapshot s)
    {
        // Split the roof into a metrology drum and a separate clean transfer wing.
        Disc(-1,4.77f,-.24f,3.34f,.82f,3.34f,"537976");
        Disc(-1,5.20f,-.24f,3.51f,.16f,3.51f,Cream);
        Custom("m08.metrology",()=>Profile(12,(-.5f,.5f,0),(.22f,.46f,0),(.5f,.27f,0)),
            -1,5.54f,-.24f,3.3f,.67f,3.3f,"93afa5");
        Disc(-1,5.91f,-.24f,1.67f,.13f,1.67f,Iron);
        Disc(-1,6.02f,-.24f,1.34f,.13f,1.34f,"76aba9");
        for(int i=0;i<3;i++) {
            Bevel(2.67f,3.74f,-1.72f+i*1.1f,2.38f,.79f,.88f,"597f83");
            Piece(Form.Wedge,2.67f,4.30f,-1.72f+i*1.1f,2.51f,.43f,1.03f,"a1b6aa");
        }
        // A wafer inspection chamber with a ceramic viewport, on a glazed clerestory.
        Box(-.62f,3.81f,1.64f,5.39f,.61f,.11f,"496d74");
        Box(.07f,1.78f,2.98f,8.02f,1.42f,.15f,"739a9b");
        Disc(2.84f,3.40f,1.87f,.89f,.23f,.89f,Iron);
        Disc(2.84f,3.87f,1.87f,.69f,.11f,.69f,"59645e");
        // Paired beacons on a protective gantry repeat the alert at roofline height.
        string signal=s.Alert?(s.Plant.RedAlert?"b9503d":"cc9345"):"839787";
        for(int i=-1;i<=1;i+=2) {
            float x=2.84f+i*.52f;
            Box(x,3.74f,1.87f,.095f,.87f,.10f,Iron);
            Disc(x,4.16f,1.87f,.26f,.31f,.26f,signal);
            Disc(x,4.33f,1.87f,.31f,.07f,.31f,Iron);
        }
        Box(2.84f,4.0f,1.87f,1.07f,.11f,.12f,Iron);
        if(_lod==2) {
            for(int i=0;i<4;i++) Box(-3+i*1.55f,3.83f,1.72f,.10f,.67f,.12f,Cream);
            for(int j=0;j<3;j++) Box(2.84f,3.49f+j*.12f,2.36f,.86f,.068f,.10f,s.Alert?(s.Plant.RedAlert?"be6850":"cda25f"):"889885");
        }
    }

    private void M08Archive()
    {
        // Preserve the timber shed under an open railway-style exhibition truss.
        for (int side=-1; side<=1; side+=2) {
            Piece(Form.Block,side*1.45f,3.72f,0,2.1f,.14f,4.16f,"717f70",0,0,-side*18);
            Box(side*.44f,4.15f,0,.12f,.61f,3.92f,Cream);
            Box(side*.51f,4.17f,0,.07f,.34f,3.65f,Glazing);
            Box(side*2.51f,3.40f,0,.16f,.20f,4.25f,Iron);
            for(int end=-1;end<=1;end+=2) {
                float z=end*2.03f;
                Beam(new(side*2.50f,2.65f,z),new(side*1.85f,3.54f,z),.11f,.11f,"986d4e");
                Beam(new(0,4.17f,z),new(side*2.49f,3.37f,z),.13f,.13f,"ac855b");
                Beam(new(side*1.3f,3.37f,z),new(side*.72f,3.92f,z),.09f,.09f,Iron);
                if(side<0)Box(0,3.38f,z,4.99f,.12f,.13f,Iron);
            }
            Box(side*1.05f,1.52f,1.32f,.89f,.8f,.10f,Cream);
            Box(side*1.05f,1.52f,1.39f,.69f,.62f,.055f,Glazing);
            Box(side*1.05f,1.52f,1.43f,.06f,.62f,.04f,Cream);
        }
        Piece(Form.Wedge,0,4.54f,0,4.25f,.36f,1.28f,"956744",90);
        Box(0,1.25f,1.34f,.7f,1.37f,.14f,"604b3c");
        Box(0,.66f,1.57f,1.24f,.18f,.47f,"b6a381");
        Bevel(1.86f,.91f,1.5f,.63f,.57f,.51f,Iron);
        Piece(Form.Block,1.86f,1.24f,1.5f,.68f,.09f,.54f,Brass,0,15);
    }

    private void M08Grid()
    {
        Bevel(0,.95f,-1.68f,2.76f,1.55f,2.03f,"74847b");
        Box(0,1.78f,-1.68f,2.88f,.16f,2.15f,"485e5b");
        for(int i=-1;i<=1;i++) {
            Disc(i*.76f,2.22f,-1.68f,.23f,.82f,.23f,Cream);
            Beam(new(i*.76f,2.62f,-1.68f),new(i*.76f,2.18f,.98f),.065f,.065f,Iron);
            Box(i*.76f,1.13f,1.18f,.51f,1.95f,.76f,"a49371");
            Disc(i*.76f,2.13f,1.18f,.28f,.19f,.28f,"cc8153");
        }
        if(_lod>0)for(int j=0;j<6;j++)Box(-1.14f+j*.45f,.99f,-.59f,.14f,1.23f,.17f,Iron);
    }

    private void M08Transformer()
    {
        M08Fence(0,0,2.68f,3.32f,.92f);
        Bevel(0,.06f,0,2.75f,.23f,3.39f,Iron);
        Piece(Form.Column,0,1.24f,-.92f,.54f,2.1f,.54f,"a19b81",0,0,90);
        if(_lod>0)for(int j=0;j<7;j++)Box(-1.11f+j*.37f,.6f,1.63f,.13f,.91f,.21f,"526c67");
    }
}
