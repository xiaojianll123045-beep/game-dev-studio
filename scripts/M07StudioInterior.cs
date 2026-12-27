using Godot;

internal partial class CampusView
{
    private void M07StudioInterior(CampusRenderSnapshot site,bool timber)
    {
        bool early=site.BuiltYear<2000;
        string teal=timber?"748977":"61898a", rust=early?"b08058":timber?"b29874":"859aa1";
        // Inlaid carpets mark the three uses, flush with the original floor. Keep its central aisle.
        M07Carpet(6.1f,3.05f,11.4f,5.60f,teal,early?"b4a88d":"a7b8aa",early);
        M07Carpet(18.10f,3.05f,11.1f,5.60f,rust,timber?"ccaf87":"b5c0b2",!early);
        M07Carpet(3.15f,11.0f,5.66f,5.26f,timber?"ad8a65":"8b9b87","c4c4aa",early);
        // Low carpet tiles give the open production floor its own orientation.
        for(int bank=0;bank<2;bank++){
            float x=10.78f+bank*8.7f;
            Box(x,.177f,11.0f,8.22f,.014f,5.22f,early?"a89f88":"a6b2a8");
            for(int band=0;band<4;band++)Box(x-3.52f+band*2.15f,.188f,11.0f,.26f,.007f,5.18f,teal);
        }
        // Fixed, shallow wall workstations belong to the shell. Employee desks retain their own slots.
        for(int bay=0;bay<3;bay++){
            float x=2.08f+bay*3.95f;
            Box(x, .91f,.21f,3.44f,.14f,.39f,timber?Cedar:"728780");
            for(int side=-1;side<=1;side+=2){
                Box(x+side*1.26f,.52f,.18f,.11f,.70f,.26f,Iron);
                float screen=x+side*.72f;
                Bevel(screen,1.11f,.24f,early?.85f:.22f,.25f,.23f,early?Cream:Iron);
                Bevel(screen,1.46f,.23f,early?.78f:1.02f,early?.55f:.52f,.23f,early?"c6bda4":Iron);
                Box(screen,1.47f,.362f,early?.59f:.91f,.37f,.035f,early?"526b60":"76a1a1");
                Box(screen,.996f,.35f,.63f,.035f,.14f,"a6aba0");
            }
            M07Cloud(x,early,timber,teal);
        }
        // Meeting corner: large pin board, folded presentation ledge and an upholstered wall bench.
        Box(17.7f,1.72f,.18f,6.74f,1.87f,.20f,timber?Cedar:Iron);
        Box(17.7f,1.73f,.30f,6.48f,1.64f,.08f,early?"728575":"dbdfce");
        for(int col=0;col<3;col++){
            float x=15.62f+col*1.82f;
            Box(x,2.17f,.36f,1.39f,.08f,.035f,col==0?teal:rust);
            for(int k=0;k<3;k++)Box(x-.42f+k*.43f,1.77f-(k+col)%2*.25f,.37f,.32f,.27f,.04f,k==1?"c49362":"97aaa1");
            Bevel(x,.67f,.20f,1.73f,.41f,.25f,teal);
            Bevel(x,.48f,.24f,1.77f,.14f,.38f,early?"967859":"75897b");
        }
        Box(17.70f,.91f,.25f,6.64f,.085f,.36f,timber?Cedar:"7b8d83");
        // The kitchenette fits in the side-wall band, with the same depth as the existing window sills.
        for(int unit=0;unit<4;unit++){
            float z=8.91f+unit*.98f;
            Bevel(.11f,.60f,z,.28f,.85f,.93f,early?"ad855e":"759287");
            Box(.269f,.78f,z,.031f,.04f,.30f,Brass);
            Box(.15f,1.05f,z,.38f,.09f,.97f,Cream);
            Box(.10f,1.72f,z,.20f,.74f,.94f,early?"b79874":"c0c9b3");
        }
        Bevel(.18f,1.29f,9.9f,.26f,.40f,.48f,Iron);
        Box(.32f,1.30f,9.90f,.04f,.21f,.30f,"a8ac97");
        for(int i=0;i<3;i++)Disc(.23f,1.20f,10.65f+i*.22f,.13f,.19f,.13f,i==1?rust:Cream);
        for(int i=0;i<3;i++)M07WallPlanter(.12f,1.13f,2.36f+i*1.42f);
    }

    private void M07Carpet(float x,float z,float w,float d,string binding,string field,bool stripes)
    {
        Box(x,.171f,z,w,.018f,d,binding);
        Box(x,.184f,z,w-.31f,.009f,d-.31f,field);
        if(stripes){
            for(int i=0;i<4;i++)Box(x-w*.4f+i*.25f,.192f,z,.095f,.005f,d-.36f,binding);
        }else{
            for(int i=0;i<3;i++)Box(x+w*.5f-.44f,.192f,z-d*.5f+.61f+i*.40f,.38f,.005f,.23f,binding);
        }
    }

    private void M07Cloud(float x,bool early,bool timber,string accent)
    {
        // Cantilevered acoustic blades belong to the window head, leaving a clear view of the desks.
        for(int k=-1;k<=1;k+=2)Beam(new(x+k*1.4f,2.73f,0),new(x+k*1.4f,3.25f,1.20f),.11f,.12f,timber?Cedar:Iron);
        if(early){
            Bevel(x,3.24f,.70f,3.37f,.17f,1.08f,timber?"a57c50":"9da491");
            Box(x,3.14f,1.16f,3.16f,.06f,.12f,Cream);
        }else{
            for(int i=0;i<6;i++)Box(x-1.45f+i*.58f,3.26f,.72f,.22f,.20f,1.20f,timber?"ac8b64":accent);
            Box(x,3.17f,1.24f,3.28f,.075f,.10f,Cream);
        }
    }

    private void M07WallPlanter(float x,float y,float z)
    {
        Bevel(x,y,z,.29f,.29f,1.23f,"a77d56");
        for(int i=0;i<5;i++){
            float h=.46f+(i%3)*.20f;
            Piece(Form.Crown,x+.02f,y+.12f+h*.43f,z-.46f+i*.23f,.27f,h,.33f,i%2==0?"688761":"89a275",i*21,(i-2)*9);
        }
    }
}
