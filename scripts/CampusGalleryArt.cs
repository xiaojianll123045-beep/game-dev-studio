using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

internal partial class CampusView
{
    private void GalleryInterior(string[] exhibits)
    {
        Box(12,.19f,7,23.8f,.055f,13.8f,"aaa397");
        for(int i=0;i<12;i++)for(int j=0;j<7;j++){
            Box(1+i*2,.226f,1+j*2,1.97f,.022f,1.97f,(i+j)%2==0?"c0b8a4":"bcb09b");
        }
        M07Museum(exhibits.Length);
        // The raised display band is outside the area reserved for freely placed gallery items.
        Bevel(12,.27f,13.10f,23.65f,.14f,1.53f,"665e52");Box(12,.35f,12.39f,23.28f,.035f,.075f,Brass);
        for(int i=0;i<exhibits.Length;i++)Exhibit(exhibits[i],12+(i-(exhibits.Length-1)*.5f)*1.42f);
        for(int bay=0;bay<3;bay++){
            float x=4+bay*8;
            Box(x,1.61f,.20f,3.15f,1.77f,.14f,"5b554b");Box(x,1.61f,.29f,2.99f,1.60f,.07f,Cream);
            // A walnut picture rail joins three distinct chapters of the archive.
            Box(x,2.56f,.23f,7.96f,.12f,.18f,"825e44");
            if(bay==0){
                for(int row=0;row<3;row++)for(int col=0;col<5;col++)if((row+col)%3!=0)Box(x-.66f+col*.29f,1.31f+row*.28f,.36f,.25f,.24f,.045f,"638983");
            }else if(bay==1){
                Piece(Form.Column,x+.40f,1.72f,.35f,1.11f,.06f,1.11f,Brass,0,90);
                for(int i=0;i<3;i++)Box(x-.75f+i*.26f,1.38f+i*.13f,.40f,.20f,.56f+i*.23f,.045f,"566f70");
            }else{
                for(int i=0;i<3;i++)Piece(Form.Block,x-.72f+i*.67f,1.60f,.37f,.34f,.97f,.06f,i==1?Brass:"527b76",0,0,-28);
            }
        }
    }
    private void Exhibit(string id,float x)
    {
        const float z=13.18f;_frame=At(x,.18f,z);
        Bevel(0,.55f,0,1.13f,.78f,.83f,"726958");Box(0,.98f,0,1.20f,.13f,.90f,Cream);
        Piece(Form.DisplayGlass,0,1.47f,0,1.15f,.91f,.83f,"b2e0e8");
        // Corner shoes and a thin brass top frame make the transparent vitrine legible.
        if(_lod>0){
            for(int side=-1;side<=1;side+=2){
                Box(0,1.93f,side*.412f,1.16f,.033f,.032f,Brass);
                Box(side*.564f,1.93f,0,.032f,.033f,.83f,Brass);
                for(int end=-1;end<=1;end+=2)Box(side*.564f,1.10f,end*.406f,.043f,.16f,.043f,Iron);
            }
            Box(0,.36f,.423f,1.02f,.078f,.026f,"534d42");
        }
        if(id.StartsWith("core/",StringComparison.Ordinal) || id.StartsWith("chip/device/",StringComparison.Ordinal)) {
            Bevel(0,1.12f,0,.61f,.10f,.51f,"497667");Box(0,1.20f,0,.32f,.08f,.29f,Brass);
            for(int pin=0;pin<6;pin++)for(int side=-1;side<=1;side+=2)Box(-.24f+pin*.096f,1.13f,side*.28f,.034f,.05f,.10f,Cream);
        } else if(id.StartsWith("device/",StringComparison.Ordinal)){Bevel(0,1.17f,0,.70f,.26f,.45f,Iron);Box(.02f,1.32f,-.05f,.29f,.05f,.22f,Brass);}
        else if(id.StartsWith("award/",StringComparison.Ordinal)){Disc(0,1.13f,0,.32f,.13f,.32f,Iron);Disc(0,1.31f,0,.10f,.35f,.10f,Brass);Piece(Form.Lens,0,1.58f,0,.50f,.37f,.50f,Brass);}
        else{Piece(Form.Bevel,0,1.42f,0,.43f,.71f,.28f,"7caaa0",28);}
        M07ExhibitMount(id);
        Box(0,.81f,.43f,.47f,.12f,.026f,Brass);_frame=Transform3D.Identity;Hit(x,1,z,1.20f,1.84f,.95f,id);
    }
}
