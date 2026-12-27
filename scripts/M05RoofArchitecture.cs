using Godot;

internal partial class CampusView
{
    private void M05RoofSignature(CampusBlock b,float y,float w,float d)
    {
        var roof=M05RoofKind(b); string metal=M05Metal(b);
        if(roof=="pitched") {
            // Dormer cheeks cut into the front roof slope. Ridge direction is across the main ridge.
            float ridge=1.2f+b.Variant%4*.13f;
            for(int j=-1;j<=1;j+=2) {
                float x=j*w*.27f,z=d*.26f;
                Box(x,y+ridge*.51f,z,1.10f,.86f,1.04f,M05Skin(b));
                Piece(Form.Wedge,x,y+ridge*.51f+.68f,z,1.20f,.54f,1.38f,"746e61",90);
                Piece(Form.Pane,x,y+ridge*.54f,z+.55f,.73f,.52f,.07f,M05Glass(b));
                if(_lod>0)Box(x,y+ridge*.54f,z+.61f,.075f,.57f,.08f,Cream);
            }
            return;
        }
        for(int s=-1;s<=1;s+=2){
            Box(0,y+.33f,s*(d/2-.06f),w+.09f,.085f,.23f,metal);
            Box(s*(w/2-.06f),y+.33f,0,.23f,.085f,d+.09f,metal);
        }
        if(roof=="skylight") {
            for(int i=-1;i<=1;i++)for(int t=-1;t<=1;t+=2) {
                float x=i*w*.29f,z=t*d*.18f;
                for(int side=-1;side<=1;side+=2)
                    Beam(new(x,y+.82f,z),new(x+side*w*.09f,y+.34f,z),.052f,.065f,metal);
            }
        }
        if(roof!="flat")return;
        // The six crowns occupy the same flat service deck. Explicit roof systems take priority.
        int profile=M05Profile(b);
        if(b.Division=="Cloud"){
            for(int j=-1;j<=1;j++){
                float x=j*w*.27f;
                Disc(x,y+.71f,-.62f,1.29f,1.04f,1.29f,"718f92");
                Disc(x,y+1.26f,-.62f,1.43f,.17f,1.43f,Cream);
                Disc(x,y+1.37f,-.62f,1.07f,.07f,1.07f,Iron);
                if(_lod>0)for(int k=0;k<3;k++)Box(x,y+1.42f,-.62f,.91f,.045f,.075f,"a7b6ad",k*60);
            }
            return;
        }
        if(b.Region=="EM"){
            Box(-w*.24f,y+.76f,-.62f,1.32f,1.28f,1.21f,"b5a38b");
            Disc(-w*.24f,y+1.72f,-.62f,1.66f,.78f,1.66f,"698582");
            Disc(-w*.24f,y+2.13f,-.62f,1.74f,.11f,1.74f,metal);
        }else if(b.Region=="EA"){
            Bevel(-w*.22f,y+.95f,-.12f,w*.41f,1.81f,d*.53f,metal);
            Bevel(-w*.22f,y+1.91f,-.12f,w*.46f,.22f,d*.59f,Cream);
            for(int j=0;j<3;j++)Box(-w*.22f,y+.83f+j*.23f,d*.25f,w*.32f,.095f,.14f,Iron);
        }else switch(profile){
            case 0: // Two staggered monitors over the studio.
                for(int j=-1;j<=1;j+=2){
                    Box(j*w*.23f,y+.68f,j*.48f,w*.32f,.92f,1.71f,"749491");
                    Piece(Form.Wedge,j*w*.23f,y+1.31f,j*.48f,w*.37f,.47f,2.03f,metal);
                }
                break;
            case 1: // A screened mechanical court with a horizontal louver crown.
                Bevel(0,y+.92f,-.24f,w*.66f,1.53f,2.02f,Iron);
                for(int j=0;j<4;j++)Box(0,y+.46f+j*.32f,.79f,w*.69f,.13f,.25f,metal);
                Bevel(0,y+1.77f,-.24f,w*.72f,.21f,2.17f,Cream);break;
            case 2: // Open roof pergola over a planted staff terrace.
                Bevel(0,y+.29f,-.04f,w*.71f,.23f,2.72f,"88966e");
                for(int s=-1;s<=1;s+=2)for(int t=-1;t<=1;t+=2)Box(s*w*.32f,y+.88f,t*1.19f,.14f,1.21f,.14f,metal);
                for(int j=-2;j<=2;j++)Box(j*w*.16f,y+1.57f,0,.24f,.17f,2.78f,Cedar);
                for(int s=-1;s<=1;s+=2)Box(0,y+1.45f,s*1.19f,w*.72f,.15f,.16f,metal);break;
            case 3: // A polygonal lantern with a raised clerestory.
                Disc(0,y+.75f,0,w*.49f,1.13f,2.20f,"7c9994");
                Piece(Form.Lens,0,y+1.44f,0,w*.61f,.44f,2.68f,metal);
                Disc(0,y+1.71f,0,.81f,.23f,.81f,Cream);break;
            case 4: // Paired ventilation stacks with ribbed caps.
                for(int s=-1;s<=1;s+=2){
                    Disc(s*w*.23f,y+.81f,-.23f,1.31f,1.26f,1.31f,metal);
                    Disc(s*w*.23f,y+1.50f,-.23f,1.49f,.17f,1.49f,Cream);
                    Disc(s*w*.23f,y+1.62f,-.23f,1.02f,.10f,1.02f,Iron);
                }break;
            default: // Long offset glazed roof pavilion.
                Bevel(-w*.13f,y+.78f,0,w*.53f,1.22f,2.08f,M05Glass(b));
                Piece(Form.Block,-w*.13f,y+1.48f,0,w*.61f,.18f,2.51f,metal,0,-9);
                for(int j=-1;j<=1;j++)Box(-w*.13f+j*w*.22f,y+.79f,1.07f,.12f,1.25f,.14f,Cream);break;
        }
    }
}
