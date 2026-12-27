using Godot;
using System;

internal partial class CampusView
{
    private string M09Region => _snapshot.Blocks.Length > 0 ? _snapshot.Blocks[0].Region : "NA";

    private void M09Frontage(CampusRenderSnapshot site,float rear,float right)
    {
        bool early=site.Year<1995;
        string brick=M09Region switch {"EA"=>"7e9088","EU"=>"ac7c61","AU"=>"b89b70","EM"=>"a26d50",_=>"948575"};
        // Keep the walls at the plinth edge and clear the western industrial pads.
        M09Boundary(rear);
        if(!site.Heritage && !site.Fab && site.Plant.Packaging==0){
            Box(-11,-.383f,8.5f,7.24f,.10f,10.4f,early?"938570":"687473");
            for(int i=0;i<5;i++) Box(-12.16f,-.32f,3.75f+i*2.29f,4.3f,.016f,.074f,"e4d7b7");
            for(int i=0;i<4;i++) Bevel(-13.96f,-.24f,4.9f+i*2.29f,.19f,.18f,1.36f,"bdaf90");
            int occupied=site.Staff<=0?0:Math.Min(4,1+(site.Staff-1)/6);
            for(int i=0;i<occupied;i++) M09ParkedCar(site.Year,i);
        }
        for(float x=-13;x<right-2;x+=5.2f){
            Box(x,-.394f,14.89f,4.65f,.035f,.78f,site.Climate.Snow?"d0dad5":"91a07c");
            if(_lod>0) Box(x,-.295f,17.55f,.032f,.018f,.88f,"acaa99");
        }
        const float sx=16.08f, sz=16.43f;
        Bevel(sx,-.27f,sz,4.62f,.27f,1.53f,"beb49e");
        foreach(float dx in new[]{-1.87f,1.87f}) {
            Box(sx+dx,.88f,sz-.51f,.12f,2.02f,.13f,early?Cedar:Iron);
            Beam(new(sx+dx,1.62f,sz-.51f),new(sx+dx,1.91f,sz+.37f),.082f,.082f,early?Cedar:Iron);
        }
        if(early) Piece(Form.Wedge,sx,2.14f,sz,4.6f,.56f,1.78f,"945d46");
        else {
            Piece(Form.Pane,sx,.96f,sz-.52f,3.64f,1.53f,.038f,"92b7ad");
            Box(sx,1.14f,sz-.48f,3.62f,.073f,.03f,"d7c490");
            Piece(Form.Bevel,sx,1.98f,sz,4.68f,.16f,1.83f,"497578",0,-5);
            Box(sx,1.93f,sz+.85f,4.62f,.09f,.09f,Brass);
        }
        foreach(float dx in new[]{-1.26f,1.26f}) Bevel(sx+dx,.052f,sz,.16f,.40f,.52f,Iron);
        for(int i=0;i<3;i++) Box(sx,.30f,sz-.14f+i*.15f,3.2f,.088f,.13f,early?Cedar:"ab7955");
        Box(sx,.66f,sz-.29f,3.2f,.21f,.085f,"996c50");
        Disc(sx+2.56f,.68f,sz+.15f,.082f,2.08f,.082f,Iron);
        Bevel(sx+2.56f,1.62f,sz+.15f,.44f,.52f,.09f,brick);
        if(_lod==0)return;
        for(int i=0;i<3;i++) {
            float x=12.19f+i*.62f;
            foreach(float z in new[]{15.53f,16.25f}) Disc(x,-.01f,z,.072f,.79f,.072f,Iron);
            Bevel(x,.39f,15.89f,.085f,.085f,.78f,early?Iron:"819b93");
        }
    }
}
