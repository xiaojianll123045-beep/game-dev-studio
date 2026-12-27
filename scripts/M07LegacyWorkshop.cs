using Godot;

internal partial class CampusView
{
    private static bool M07BrickCovered(float x,float y)
    {
        // A brick is culled only when its whole front face falls behind an opaque backplate.
        if(x>=19.13f && x<=22.47f && y>=.27f && y<=2.75f)return true;
        if(x>=12.71f && x<=15.69f && y>=1.08f && y<=2.80f)return true;
        if(y<1.27f || y>2.29f)return false;
        for(int bay=0;bay<5;bay++)if(bay!=3 && Mathf.Abs(x-(2+bay*4.15f))<.83f)return true;
        return false;
    }

    private void M07LegacyWorkshop()
    {
        // Repair bay viewed from the open side: an overhead trolley and a black/yellow crane girder.
        Box(3.0f,3.37f,5.29f,6.12f,.39f,.23f,"bf914e");
        Box(3.0f,3.62f,5.29f,6.22f,.10f,.35f,Iron);
        Box(3.0f,3.13f,5.29f,6.22f,.095f,.34f,Iron);
        for(int end=0;end<2;end++)for(int i=0;i<3;i++)
            Piece(Form.Block,.28f+end*4.93f+i*.32f,3.37f,5.425f,.13f,.33f,.03f,"5f5948",0,0,-24);
        Bevel(3.80f,3.04f,5.28f,.61f,.30f,.44f,"92714a");
        Disc(3.80f,2.76f,5.28f,.045f,.46f,.045f,Iron);
        Custom("m07.tyre",()=>new TorusMesh{InnerRadius=.38f,OuterRadius=.5f,Rings=16,RingSegments=6},3.8f,2.48f,5.28f,.27f,.27f,.27f,Iron,0,90);
        for(int i=0;i<2;i++){
            float z=.92f+i*2.55f;
            Piece(Form.Block,1.38f,3.98f,z,3.24f,.14f,1.06f,"8c6850",0,0,23);
            Piece(Form.Block,4.54f,3.98f,z,3.24f,.14f,1.06f,"9b7456",0,0,-23);
            for(int j=-1;j<=1;j+=2){
                Piece(Form.Block,1.38f,4.06f,z+j*.43f,3.24f,.067f,.067f,"c7976d",0,0,23);
                Piece(Form.Block,4.54f,4.06f,z+j*.43f,3.24f,.067f,.067f,"c7976d",0,0,-23);
            }
        }
        Box(3.04f,.198f,3.01f,3.89f,.013f,3.66f,"847d6d");
        for(int i=-1;i<=1;i+=2){
            Box(3.04f+i*1.88f,.209f,3.01f,.11f,.007f,3.62f,"d7b477");
            Box(3.04f,.210f,3.01f+i*1.76f,3.85f,.007f,.11f,"d7b477");
        }
        for(int i=0;i<6;i++)Box(1.80f+i*.49f,.211f,3.18f,.06f,.008f,1.55f,"6c6c60");
    }
}
