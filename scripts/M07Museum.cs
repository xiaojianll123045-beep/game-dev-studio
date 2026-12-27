using Godot;

internal partial class CampusView
{
    private void M07Museum(int count)
    {
        // Stone and brass floor inlay doubles as a circulation guide without occupying placement space.
        for(int side=-1;side<=1;side+=2){
            Box(12,.246f,7+side*5.11f,21.64f,.009f,.17f,"687e75");
            Box(12+side*10.75f,.246f,7,.17f,.009f,10.37f,"687e75");
            Box(12,.247f,7+side*4.86f,21.12f,.009f,.044f,Brass);
        }
        Disc(12,.250f,7,5.24f,.016f,5.24f,"827863");
        Disc(12,.263f,7,4.98f,.009f,4.98f,"ccba91");
        Disc(12,.272f,7,4.66f,.008f,4.66f,"698077");
        for(int i=0;i<8;i++){
            float a=Mathf.Tau*i/8;
            Piece(Form.Wedge,12+Mathf.Sin(a)*1.04f,.282f,7+Mathf.Cos(a)*1.04f,.60f,.015f,1.67f,i%2==0?"dec99b":"ada888",i*45,0,0);
        }
        Piece(Form.Lens,12,.299f,7,1.01f,.027f,1.01f,"c4a16b");
        // The back wall is a walnut archive with three recessed galleries, indirect cornice and spot heads.
        for(int bay=0;bay<3;bay++){
            float x=4+bay*8;
            Box(x,1.57f,.10f,7.83f,2.85f,.22f,"685548");
            for(int side=-1;side<=1;side+=2){
                float pier=x+side*2.99f;
                Box(pier,1.50f,.25f,1.59f,2.60f,.16f,"8e7054");
                for(int row=0;row<4;row++){
                    for(int col=-1;col<=1;col+=2){
                        float drawer=pier+col*.36f, height=.57f+row*.56f;
                        Bevel(drawer,height,.355f,.65f,.47f,.074f,(row+bay)%2==0?"aa8861":"9c7956");
                        if(_lod>0)Box(drawer,height+.04f,.402f,.22f,.079f,.021f,Brass);
                    }
                }
            }
            Box(x,2.96f,.12f,7.96f,.20f,.55f,"665748");
            Box(x,2.85f,.41f,7.88f,.065f,.052f,Brass);
            for(int side=-1;side<=1;side+=2)M07Spot(x+side*.93f,2.75f,.58f,-26);
        }
        // Overhead track rises from the display band. Slim uprights sit behind the line of cases.
        for(int bay=0;bay<3;bay++){
            float x=4+bay*8;
            Box(x,2.99f,12.58f,7.94f,.13f,.16f,"53635a");
            Box(x,2.90f,12.59f,7.87f,.044f,.12f,Brass);
            for(int side=-1;side<=1;side+=2)M07Spot(x+side*1.82f,2.78f,12.63f,24);
        }
        for(int pier=0;pier<4;pier++){
            float x=.35f+pier*7.76f;
            Box(x,1.66f,12.56f,.10f,2.64f,.12f,"56665c");
            Box(x,.47f,12.56f,.30f,.21f,.30f,Brass);
            for(int side=-1;side<=1;side+=2){
                if((pier==0&&side<0)||(pier==3&&side>0))continue;
                Beam(new(x,2.37f,12.56f),new(x+.63f*side,2.96f,12.56f),.079f,.10f,Brass);
            }
        }
        if(count<=12){
            // The lecterns use only unallocated ends of the existing exhibit platform.
            for(int side=-1;side<=1;side+=2){
                float x=12+side*10.67f;
                Bevel(x,.47f,13.15f,1.09f,.19f,.85f,"705f50");
                Bevel(x,.86f,13.15f,.45f,.67f,.40f,"917450");
                Piece(Form.Bevel,x,1.30f,13.15f,1.17f,.13f,.76f,Iron,0,-18);
                Piece(Form.Block,x,1.375f,13.15f,1.05f,.036f,.65f,Cream,0,-18);
                for(int i=0;i<3;i++)Piece(Form.Block,x-.30f+i*.28f,1.407f,13.15f,.18f,.018f,.34f,i==1?Brass:"769388",0,-18);
            }
        }
    }

    private void M07ExhibitMount(string id)
    {
        // A dark fabric liner separates pale artefacts from the light stone pedestal.
        Box(0,1.052f,0,1.08f,.018f,.76f,"606e66");
        Box(0,.56f,.424f,.78f,.23f,.043f,"8b7557");
        if(id.StartsWith("award/",System.StringComparison.Ordinal)){
            for(int side=-1;side<=1;side+=2){
                Custom("m07.trophyHandle",()=>new TorusMesh{InnerRadius=.29f,OuterRadius=.5f,Rings=12,RingSegments=5},side*.21f,1.48f,0,.24f,.26f,.23f,Brass,0,90);
            }
        }else if(id.StartsWith("device/",System.StringComparison.Ordinal)){
            Box(0,1.19f,.235f,.48f,.099f,.028f,"738b82");
            for(int slot=0;slot<4;slot++)Box(-.23f+slot*.13f,1.31f,.14f,.077f,.017f,.08f,Iron);
        }else if(id.StartsWith("core/",System.StringComparison.Ordinal)||id.StartsWith("chip/device/",System.StringComparison.Ordinal)){
            for(int strip=0;strip<3;strip++)Box(-.21f+strip*.21f,1.178f,.19f,.11f,.025f,.071f,"abb0a0");
        }else{
            Piece(Form.Block,.077f,1.44f,.14f,.30f,.42f,.024f,"d8bd8d",28);
            Piece(Form.Block,.077f,1.51f,.16f,.22f,.14f,.022f,"698983",28);
        }
    }

    private void M07Spot(float x,float y,float z,float tilt)
    {
        Disc(x,y+.058f,z,.07f,.26f,.07f,Iron);
        Piece(Form.Column,x,y-.10f,z,.20f,.28f,.20f,"5a6159",0,tilt);
        float angle=Mathf.DegToRad(tilt);
        Piece(Form.Column,x,y-.10f-.147f*Mathf.Cos(angle),z-.147f*Mathf.Sin(angle),.16f,.025f,.16f,"f3dfad",0,tilt);
    }
}
