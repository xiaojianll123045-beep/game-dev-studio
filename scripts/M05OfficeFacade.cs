using Godot;

internal partial class CampusView
{
    // Six facade sections sharing the studio floor plate. Geometry follows each upper setback.
    private void M05OfficeBay(CampusBlock b,int floor,float w,float d)
    {
        float y=floor*1.87f,z=d/2; string metal=M05Metal(b);
        bool dark=M05Closed(b,floor);
        string glazing=M05Light(b,dark);
        switch(M05Profile(b)) {
            case 0: // Paired bay windows with a deep central pier.
                for(int s=-1;s<=1;s+=2){
                    float x=s*w*.26f;
                    Bevel(x,y+.94f,z+.065f,w*.32f,1.53f,.43f,metal);
                    Piece(dark?Form.Block:Form.Pane,x,y+.99f,z+.29f,w*.27f,1.10f,.07f,glazing);
                    Box(x,y+.39f,z+.29f,w*.34f,.14f,.29f,Cream);
                    if(_lod>0)Box(x,y+1.03f,z+.34f,.075f,1.12f,.055f,metal);
                }break;
            case 1: // Broad louvers turn the side elevation into a screened service wall.
                Box(w*.27f,y+.94f,z+.10f,w*.38f,1.73f,.26f,Iron);
                for(int j=0;j<(_lod==0?3:5);j++){
                    float height=_lod==0?.46f:.28f;
                    Piece(Form.Block,w*.27f,y+.36f+j*height,z+.28f,w*.40f,.12f,.30f,metal,0,-15);
                }
                break;
            case 2: // Garden balconies underneath the pergola, with solid end cheeks.
                if(floor==0)break;
                Bevel(-w*.13f,y+.20f,z+.14f,w*.62f,.23f,.83f,metal);
                Box(-w*.13f,y+.44f,z+.50f,w*.60f,.33f,.14f,"9b9375");
                for(int j=-1;j<=1;j++)Bevel(-w*.13f+j*w*.17f,y+.65f,z+.40f,w*.16f,.23f,.24f,j==0?"85946a":"697c5b");
                break;
            case 3: // Bow-front reading room beneath the circular lantern.
                float xBow=w*.17f;
                Disc(xBow,y+.94f,z-.09f,w*.51f,1.75f,1.17f,metal);
                Disc(xBow,y+.99f,z-.08f,w*.52f,1.17f,1.23f,glazing);
                Disc(xBow,y+1.73f,z-.08f,w*.56f,.17f,1.34f,Cream);
                if(_lod>0)for(int j=-1;j<=1;j++)Box(xBow+j*w*.17f,y+.99f,z+(j==0?.54f:.39f),.07f,1.21f,.10f,metal);
                break;
            case 4: // Braced end tower. Alternating diagonals have a visible landing at each floor.
                float xEnd=-w*.26f;
                for(int s=-1;s<=1;s+=2)Box(xEnd+s*w*.155f,y+.94f,z+.21f,.17f,1.87f,.30f,metal);
                int dir=floor%2==0?1:-1;
                Beam(new(xEnd-dir*w*.15f,y+.18f,z+.25f),new(xEnd+dir*w*.15f,y+1.71f,z+.25f),.15f,.18f,metal);
                break;
            default: // Tall precast fins break the ribbon windows into deep recessed bays.
                for(int j=0;j<4;j++){
                    float x=(-.36f+j*.22f)*w;
                    Box(x,y+.94f,z+.14f,.17f,1.87f,.53f,"b7a783");
                    if(_lod==2)Box(x,y+.94f,z+.42f,.10f,1.83f,.045f,metal);
                }break;
        }
    }
}
