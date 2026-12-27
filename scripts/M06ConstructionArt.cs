using Godot;
using System;

internal partial class CampusView
{
    private void M06Foundation(float x,float bay)
    {
        Box(x,.012f,0,bay,.025f,.45f,"665648");
        foreach(int side in new[]{-1,1}){
            Box(x,.13f,side*.17f,bay*.96f,.21f,.045f,"a28160");
            if(_lod>0)Box(x,.38f,side*.075f,bay*.81f,.031f,.03f,"856653");
            for(int j=-1;j<=1;j+=2) Disc(x+j*bay*.32f,.29f,side*.075f,.029f,.52f,.029f,"805c4c");
        }
    }

    private void M06Crane(float width,float depth,float scaffold)
    {
        var save=_frame;
        _frame*=At(-width*.41f,0,-depth*.37f);
        float height=Math.Min(scaffold+1.8f,10),boom=Math.Min(4.6f,width*.62f),mast=.36f;
        const string steel="bb9155", edge="d4ad6c";
        Box(0,.10f,0,.83f,.20f,.78f,"7a8078");
        for(int s=-1;s<=1;s+=2)for(int t=-1;t<=1;t+=2)Box(s*mast/2,height/2,t*mast/2,.053f,height,.053f,edge);
        int tiers=Math.Max(2,(int)Math.Ceiling(height/.86f));
        for(int j=0;j<tiers;j++){
            float y=j*height/tiers,top=(j+1)*height/tiers;
            for(int s=-1;s<=1;s+=2){Beam(new(-mast/2,y,s*mast/2),new(mast/2,top,s*mast/2),.045f,.046f,steel);Box(0,top,s*mast/2,mast,.046f,.045f,steel);}
        }
        Disc(0,height,0,.55f,.18f,.55f,Iron);
        Box((boom-.8f)/2,height+.17f,0,boom+.8f,.11f,.27f,steel);
        Beam(new(-.76f,height+.20f,0),new(0,height+.96f,0),.055f,.055f,edge);
        Beam(new(0,height+.96f,0),new(boom*.88f,height+.19f,0),.045f,.045f,Iron);
        Box(-.58f,height+.33f,0,.45f,.30f,.41f,"83897f");
        Bevel(.15f,height+.41f,.17f,.42f,.44f,.34f,edge);Box(.16f,height+.46f,.35f,.32f,.23f,.03f,"587b81");
        float reach=boom*.81f;Box(reach,height*.81f,0,.028f,height*.38f,.028f,Iron);Bevel(reach,height*.62f,0,.18f,.18f,.13f,Brass);
        _frame=save;
    }
}
