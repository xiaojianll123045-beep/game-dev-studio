using Godot;
using System;

internal partial class CampusView
{
    // Pieces here are visible from above: the silhouette and roof plan still read
    // at StartingDistance, where mullions or differences in glazing disappear.
    private void M03ExteriorFinish(string id,CampusBlock block,float roof)
    {
        switch(id) {
            case "BP21": {
                M03Crane(.15f,0,3.12f,6.7f,2.39f);
                for(int side=-1;side<=1;side+=2){
                    Box(side*3.58f,roof+.21f,0,.21f,.22f,5.86f,"bd985d");
                    Box(side*3.58f,roof+.62f,-1.8f,.18f,.93f,.25f,Iron);
                }
                Box(0,roof+1.14f,-1.8f,7.62f,.29f,.39f,"c19755");
                Box(-2.22f,roof+.93f,-1.8f,.61f,.27f,.50f,Iron);break;
            }
            case "BP22": {
                // Tile hips face both the public street and the open cloister.
                for(int side=-1;side<=1;side+=2){
                    Piece(Form.Wedge,0,roof+.27f,side*2.2f,8.13f,.61f,1.89f,"9e6552");
                    Piece(Form.Wedge,side*3.02f,roof+.27f,0,2.95f,.61f,1.96f,"b27758",90);
                    Box(0,roof+.59f,side*2.2f,8.09f,.13f,.16f,"d9b293");
                }
                M03Grove(-.4f,0,.75f,1);break;
            }
            case "BP23": {
                // Raised service blades at four compass points interrupt the crown.
                for(int q=0;q<4;q++){
                    float a=q*Mathf.Pi/2;float x=Mathf.Cos(a)*3.26f,z=Mathf.Sin(a)*2.66f;
                    Piece(Form.Wedge,x,roof+.30f,z,1.22f,.63f,.91f,"91b1ac",90-q*90);
                }
                Disc(0,.03f,0,4.79f,.14f,3.7f,"8b9b71");Disc(0,.14f,0,2.37f,.13f,1.65f,"79a29d");
                M03Grove(-1.48f,.38f,.52f,0);M03Grove(1.45f,-.34f,.61f,1);break;
            }
            case "BP24": {
                for(int i=1;i<Math.Min(6,block.Floors);i++){
                    float x=4-i*.76f+.43f,y=i*1.87f;
                    for(int j=-1;j<=1;j++)Piece(Form.Crown,x,y+.62f,j*1.56f,.62f,.47f,.95f,j==0?"9ea36a":"788d62",j*16);
                    Box(x+.23f,y+.76f,0,.055f,.07f,5.44f,"8b8068");
                }
                for(int j=-1;j<=1;j++)Box(-1.95f+j*1.12f,roof+.41f,0,.09f,.15f,4.51f,"bbb89e");break;
            }
            case "BP25": {
                // Archive wing with dry coolers. Validation wing has twin exhaust risers.
                if(block.Floors>=4){
                    for(int side=-1;side<=1;side+=2){
                        Disc(side*2.94f,roof+.88f,-1.72f,.85f,1.74f,.85f,"6d8686");
                        Disc(side*2.94f,roof+1.72f,-1.72f,1.08f,.17f,1.08f,"c3b895");
                        Disc(side*2.94f,roof+1.83f,-1.72f,.71f,.13f,.71f,Iron);
                    }
                }else{
                    for(int j=-1;j<=1;j++)Box(j*2.25f,roof+.58f,-1.67f,.48f,.46f,1.15f,"c0aa7e");
                    Box(0,roof+.49f,-2.19f,5.10f,.32f,.35f,"ad9c77");
                }
                for(int j=-1;j<=1;j++)Box(3.96f,roof*.50f,j*1.60f,.21f,roof,.22f,"627b7b");break;
            }
            case "BP26": {
                // Two pitched shade sails meet above the gutter. Translucent strip
                // between them brings daylight inside the deep shaded studio.
                Piece(Form.Block,0,roof+.85f,-1.66f,8.25f,.21f,2.46f,"788a78",0,17);
                Piece(Form.Block,0,roof+.70f,.72f,8.25f,.19f,2.12f,"b1ac85",0,-15);
                Box(0,roof+.68f,-.50f,8.24f,.11f,.27f,"768f8d");
                for(int j=-3;j<=3;j++)Piece(Form.Block,j*1.1f,roof+.98f,-1.66f,.08f,.11f,2.45f,"a8af91",0,17);
                M03Grove(3.78f,2.71f,.56f,0);break;
            }
            case "BP27": {
                // The old dispatch office retains the square rooftop clock turret.
                if(block.Floors>1){
                    float x=-2.4f;Box(x,roof+1.03f,-.18f,1.39f,1.68f,1.29f,"ae7357");
                    Piece(Form.Column,x,roof+1.36f,.49f,.71f,.10f,.71f,"dec9a0",0,90);
                    Box(x,roof+1.45f,.56f,.055f,.24f,.055f,Iron);Box(x+.09f,roof+1.35f,.56f,.20f,.05f,.055f,Iron);
                    Piece(Form.Wedge,x,roof+2.04f,-.18f,1.66f,.55f,1.62f,"6d7b6f");
                }
                for(int j=-1;j<=1;j++)Box(j*2.52f,1.60f,3.13f,.15f,.16f,.83f,"b58c65");break;
            }
            case "BP28": {
                for(int j=-1;j<=1;j++)M03Grove(j*2.22f,-.76f,.65f,j+2,roof+.3f);
                for(int k=0;k<4;k++)Box(-2.27f+k*1.49f,roof+.78f,1.65f,1.21f,.13f,.81f,"c5aa77");
                Box(0,roof+.46f,1.65f,6.4f,.61f,.12f,"9c8256");
                break;
            }
            case "BP29": {
                // Paired communications blades above the recessed equipment deck.
                for(int j=0;j<2;j++){
                    float x=-2.82f+j*1.46f;
                    Box(x,roof+1.34f,-.88f,.31f,2.65f,2.87f,"587784");
                    Piece(Form.Wedge,x,roof+2.83f,-.88f,.49f,.60f,2.87f,"a79b79");
                }
                // External diagonal transfer braces emphasize the four-storey sections.
                for(int i=0;i+4<=block.Floors-3;i+=4)Beam(new(-3.57f,i*1.87f+.25f,2.74f),new(-1.64f,(i+4)*1.87f-.21f,2.74f),.19f,.17f,"bd9768");break;
            }
            case "BP30": {
                for(int j=-1;j<=1;j++){
                    float z=j*1.63f;Box(3.17f,roof+.45f,z,1.53f,.33f,.39f,"a99e80");
                    for(int k=1;k<block.Floors;k+=2)Disc(3.96f,k*1.87f,z,.49f,.15f,.49f,"655f52");
                }
                Bevel(-.5f,roof+.43f,-1.82f,5.8f,.85f,1.36f,"7c8c86");
                for(int j=-2;j<=2;j++)Box(j*1.03f-.5f,roof+.65f,-1.11f,.82f,.33f,.09f,"455e60");break;
            }
        }
    }
}
