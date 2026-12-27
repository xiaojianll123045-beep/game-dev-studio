using Godot;
using System;

internal partial class CampusView
{
    private void M04Solar(float x,float y,float z,float width,float depth)
    {
        Piece(Form.Block,x,y,z,width,.15f,depth,"506673",0,12);
        for(int i=-1;i<=1;i++)Piece(Form.Block,x+i*width*.32f,y+.086f,z,width*.30f,.035f,depth*.92f,"374f65",0,12);
    }
    private void M04Planter(float x,float y,float z,float w)
    {
        Bevel(x,y,z,w,.43f,.68f,"8c8570");Bevel(x,y+.31f,z,w*.91f,.43f,.55f,"849265");
    }
    private void M04Chimney(float x,float y,float z)
    {
        Disc(x,y+.53f,z,.88f,1.08f,.88f,M04Steel);Disc(x,y+1.12f,z,1.2f,.18f,1.2f,"aa9976");
    }
    private void M04Vent(float x,float y,float z,float w)
    {
        Bevel(x,y+.29f,z,w,.55f,.94f,"898e83");
        for(int j=-1;j<=1;j++)Box(x+j*w*.24f,y+.60f,z,.10f,.13f,.83f,Iron);
    }
    private void M04Hoist(float x,float y,float z)
    {
        Bevel(x,y-.23f,z,.89f,.48f,.78f,"866749");Disc(x,y-.61f,z,.09f,.40f,.09f,Iron);Box(x,y-.85f,z,.39f,.13f,.16f,Iron);
    }

    private void M04Portal(int n,int storey,int top)
    {
        // Posts flank the opening. All apparatus hangs above the doorway or stands outside its clear width.
        float w=n is 31 or 37 or 40?4.6f:3.8f;
        string tint=n switch{31 or 32 or 35 or 36=>M04Pine,33 or 34=>M04Clay,39=>Brass,_=>M04Steel};
        for(int s=-1;s<=1;s+=2)Box(s*w/2,1.32f,.38f,.32f,2.64f,.48f,tint);
        if(storey>0){Box(0,2.72f,.23f,w+.36f,.24f,.92f,tint);return;}
        switch(n){
            case 31:
                for(int s=-1;s<=1;s+=2){Piece(Form.Block,s*w*.26f,3.02f,.50f,w*.55f,.20f,2.64f,"698071",0,0,s*14);M04Keg(s*(w*.5f+.73f),.82f);}
                break;
            case 32:
                Piece(Form.Wedge,0,3.26f,.54f,2.93f,1.22f,w+.8f,"985f49",90);Box(0,2.62f,.53f,w+.77f,.22f,2.93f,Cedar);
                for(int s=-1;s<=1;s+=2)M04Planter(s*(w*.5f+.78f),.25f,.78f,1.16f);
                break;
            case 33:
                for(int i=0;i<3;i++){float z=i*.55f;Box(0,2.68f+i*.16f,z,w+.52f,.32f,.39f,i==1?"a98368":M04Clay);for(int s=-1;s<=1;s+=2)Box(s*(w*.5f+.08f*i),1.32f,z,.39f,2.69f,.39f,"a98671");}
                break;
            case 34:
                Bevel(0,2.75f,.73f,w+1.25f,.45f,2.51f,"b47755");Box(0,2.78f,1.96f,w+.97f,.16f,.11f,Cream);break;
            case 35:
                M04Solar(0,2.94f,.61f,w+1.25f,2.52f);
                for(int s=-1;s<=1;s+=2)Beam(new(s*w*.51f,1.5f,.35f),new(s*w*.55f,2.91f,1.55f),.22f,.24f,M04Pine);break;
            case 36:
                for(int j=0;j<5;j++)Piece(Form.Block,0,2.75f,j*.41f,w+.56f,.15f,.53f,M04Pine,0,22);break;
            case 37:
                Piece(Form.Column,0,2.72f,.32f,.54f,w+.32f,.54f,Iron,0,0,90); // rolled door housing below the projecting cap
                Box(0,2.79f,.19f,w+.64f,.53f,.66f,M04Steel);Box(0,3.13f,.42f,w+.85f,.20f,1.34f,"98aba9");
                for(int s=-1;s<=1;s+=2){Box(s*(w*.5f+.11f),.6f,.67f,.29f,1.2f,.3f,Brass);Box(s*(w*.5f+.11f),.69f,.67f,.31f,.22f,.32f,Iron);}break;
            case 38:
                Box(0,2.76f,.46f,w+.6f,.43f,1.67f,"ac7657");for(int s=-1;s<=1;s+=2)Box(s*w*.5f,1.32f,1.13f,.28f,2.66f,.32f,M04Steel);break;
            case 39:
                Disc(0,2.88f,.51f,w+1.25f,.32f,2.78f,Brass);Disc(0,2.68f,.51f,w+.88f,.13f,2.48f,Iron);
                for(int s=-1;s<=1;s+=2){Disc(s*(w*.5f+.72f),.33f,.68f,.95f,.6f,.95f,"938a76");Piece(Form.Crown,s*(w*.5f+.72f),1.14f,.68f,1.02f,1.39f,1.02f,M04Leaf);}break;
            case 40:
                Box(0,2.83f,.5f,w+.92f,.33f,.56f,Brass);Box(0,3.04f,.5f,w+.92f,.15f,.77f,Iron);M04Hoist(-w*.40f,2.70f,.5f);break;
        }
    }
    private void M04Keg(float x,float z){Disc(x,.57f,z,.81f,1.14f,.81f,"6c827b");Disc(x,.91f,z,.85f,.10f,.85f,Iron);}

    // Flush contrasting floor finishes are laid below furniture. No new solid object in the working area.
    private void M04FloorInlays(int n,float w,float d,int storey)
    {
        float x=w*.5f,z=d*.5f;
        string line=n switch{31=>"a88c64",32=>"bba382",33=>"aa9489",34=>"93a8a8",35=>"91a183",36=>"aca078",37=>"91a0a0",38=>"a39278",39=>"9fa9aa",_=>"b79f71"};
        // Perimeter finish, kept away from the access path on the short ends.
        for(int side=-1;side<=1;side+=2){
            Box(0,.052f,side*(z-.65f),w-1.0f,.018f,1.13f,line);
            for(int end=-1;end<=1;end+=2)Box(side*(x-.63f),.052f,end*(z*.53f),1.08f,.018f,z*.76f,line);
        }
        // Different paving patterns in the threshold zone: timber decking, docking guides, stone joints.
        for(int side=-1;side<=1;side+=2){
            if(n is 31 or 37 or 40){for(int j=0;j<5;j++)Box(side*(x-1.5f-j*.86f),.068f,z-1.18f,.34f,.02f,1.23f,"c5a05d",-26);}
            else if(n is 32 or 35 or 36){for(int j=0;j<3;j++)Box(0,.066f,side*(z-.28f-j*.34f),w-1.0f,.015f,.055f,"96846c");}
            else {int count=Math.Max(2,(int)(w/3.4f));for(int j=1;j<count;j++)Box(-x+w*j/count,.068f,side*(z-.64f),.09f,.02f,1.12f,"847d70");}
        }
    }
}
