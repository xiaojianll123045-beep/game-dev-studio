using Godot;

internal partial class CampusView
{
    private void M04ExteriorDetail(int n,int floor,int count,float w,float d,bool quiet)
    {
        bool ground=floor==0,top=floor==count-1;
        float z=d*.5f;
        switch(n){
            case 31:
                // Raised clerestory over the repair bench, scavenged zinc vents and water recovery.
                Box(.4f,2.24f,-.5f,3.91f,.80f,1.52f,M04Pine);
                Piece(quiet?Form.Block:Form.Pane,.4f,2.33f,.28f,3.6f,.39f,.08f,quiet?"526868":"acc4b7");
                Piece(Form.Block,.4f,2.72f,-.5f,4.32f,.18f,1.94f,"496c64",0,7);
                for(int s=-1;s<=1;s+=2){M04Keg(s*3.59f,2.71f);Box(s*3.59f,1.48f,2.52f,.10f,1.16f,.10f,Iron);}
                for(int j=0;j<4;j++)Box(1.15f+j*.53f,1.02f,z+.04f,.12f,1.27f,.16f,Cedar);
                break;
            case 32:
                for(int s=-1;s<=1;s+=2){
                    Box(s*(w/2+.04f),.53f,0,.25f,.12f,d+.1f,Cedar);
                    for(int j=-1;j<=1;j++)Box(s*(w/2+.09f),.95f,j*1.85f,.18f,1.68f,.17f,M04Pine);
                }
                if(!ground){Box(0,.31f,z+.32f,2.18f,.16f,.69f,Cedar);M04Planter(0,.49f,z+.43f,1.65f);}
                if(top){for(int j=-1;j<=1;j++)Box(j*2.6f,2.82f,0,.14f,.12f,d+.34f,Cedar);}
                break;
            case 33:
                if(top){for(int s=-1;s<=1;s+=2){Box(s*3.04f,2.03f,0,.60f,.25f,2.48f,"879875");M04Vent(s*2.72f,2.05f,-1.64f,1.32f);} }
                if(ground){Box(0,1.61f,z+.29f,2.42f,.25f,.74f,M04Clay);for(int s=-1;s<=1;s+=2)Box(s*1.16f,.83f,z+.26f,.26f,1.54f,.47f,"926d59");}
                break;
            case 34:
                if(floor>=4)for(int s=-1;s<=1;s+=2){Box(s*(w*.5f-.28f),.93f,z+.08f,.16f,1.87f,.24f,Cream);Box(s*(w*.5f+.05f),.93f,-.63f,.20f,1.87f,.37f,M04Steel);}
                if(floor==3){M04Planter(-3.37f,2.04f,.45f,.93f);Box(-3.35f,2.15f,-1.42f,.93f,.45f,1.16f,M04Steel);}
                break;
            case 35:
                for(int s=-1;s<=1;s+=2){Box(s*(w/2+.06f),1.0f,.28f,.19f,1.66f,.32f,Cedar);if(ground)M04Planter(s*2.86f,.25f,z+.30f,1.46f);}
                if(top && count==1){M04Vault(0,2.07f,2.32f,2.25f,.62f,1.17f,"a6b6a5");}
                if(top && count==3){Box(3.30f,2.18f,2.34f,.87f,.56f,.7f,M04Pine);}
                if(top){Disc(-3.39f,2.33f,-2.13f,.52f,.99f,.52f,"6c8579");Disc(-3.39f,2.88f,-2.13f,.68f,.14f,.68f,Iron);}
                break;
            case 36:
                for(int s=-1;s<=1;s+=2)for(int j=-1;j<=1;j++)Box(s*(w/2+.13f),1,j*1.51f,.41f,1.60f,.29f,"927857",s*24);
                if(top){M04Chimney(-1.54f,2.32f,-.51f);M04Chimney(-.17f,2.32f,-.51f);}
                break;
            case 37:
                Box(.95f,.83f,z+.07f,2.62f,1.62f,.21f,"788b8a");
                for(int j=0;j<5;j++)Box(.95f,.25f+j*.26f,z+.20f,2.43f,.066f,.07f,"526c70");
                for(int s=-1;s<=1;s+=2){Box(.95f+s*1.4f,.42f,z+.33f,.14f,.84f,.17f,Brass);Box(.95f+s*1.4f,.47f,z+.33f,.16f,.17f,.19f,Iron);}
                break;
            case 38:
                for(int j=-1;j<=1;j++){
                    if(top && count>=4 && j==-1)continue;
                    float front=((floor+j+2)%2==0?.27f:-.27f)+2.72f;
                    for(int s=-1;s<=1;s+=2)Box(j*2.61f+s*1.14f,1.64f,front+.05f,.23f,.26f,.25f,Iron);
                    if(top && j!=0){Piece(Form.Wedge,j*2.61f,2.22f,-.41f,1.86f,.59f,3.36f,"78969b");Box(j*2.61f,2.52f,-.41f,1.91f,.085f,.16f,Cream);}
                }break;
            case 39:
                if(floor is 16 or 23){Box(0,.16f,0,6.54f,.24f,5.81f,Brass);for(int s=-1;s<=1;s+=2)Beam(new(s*3.0f,.19f,2.55f),new(s*2.28f,1.78f,2.22f),.20f,.29f,Cream);}
                break;
            case 40:
                if(top && count==1){Box(-2.55f,2.23f,-1.6f,1.29f,.55f,1.45f,M04Steel);M04Chimney(-2.55f,2.5f,-1.6f);}
                if(top && count==3){for(int k=-1;k<=1;k++)Box(k*1.38f,2.06f,1.38f,1.16f,.28f,1.21f,"9aaeab");}
                if(top){Box(1.22f,2.36f,1.34f,1.36f,.75f,.98f,M04Steel);Piece(quiet?Form.Block:Form.Pane,1.22f,2.42f,1.85f,1.11f,.36f,.08f,quiet?"485452":"9fb8b0");M04Hoist(.88f,3.0f,.44f);}
                if(ground){Box(1.35f,.76f,z+.06f,1.82f,1.42f,.13f,Iron);Box(1.35f,1.52f,z+.23f,2.36f,.19f,.48f,Brass);}
                break;
        }
    }
}
