using Godot;
using System;
using System.Linq;

internal partial class CampusView
{
    private const float M04Storey = 1.87f;
    private const string M04Pine="be9165", M04Steel="537078", M04Clay="b56648", M04Leaf="81956e";

    private bool PresetDExterior(string id, CampusBlock block)
    {
        if (!int.TryParse(id.AsSpan(2),out int n) || n is <31 or >40) return false;
        int floors=Math.Max(1,block.Floors);
        string wall=block.Wall switch {"timber"=>"b59270","curtain"=>"5d7981","block"=>"a99e91",_=>"c4c2af"};
        string roof=block.Roof switch {"green_roof"=>M04Leaf,"pitched"=>M04Clay,_=>"748981"};
        string glass=block.Glass switch {"triple"=>"527681","double"=>"729593",_=>"84aaa8"};
        Bevel(0,-.13f,0,8.8f,.36f,6.83f,block.Structure=="tower"?Iron:"909688");
        for(int i=0;i<floors;i++) {
            float y=i*M04Storey;
            bool sky=n==39 && i is 16 or 23;
            bool quiet=i<block.QuietFloors.Length && block.QuietFloors[i];
            float w=n switch {34 when i>=4=>5.35f,39 when sky=>5.1f,39=>6.4f,36=>6.85f,31=>7.55f,_=>7.8f};
            float d=n switch {34 when i>=4=>4.35f,39 when sky=>3.75f,31 or 36=>4.7f,_=>5.65f};
            float dx=n==34&&i>=4?.65f:0;
            var saved=_frame;_frame=saved*At(dx,y,0);
            if(n==33) {
                // Leave the court open all the way down to grade, including the upper roof.
                for(int s=-1;s<=1;s+=2){Box(0,.91f,s*2.03f,w,1.82f,1.59f,wall);Box(s*3.03f,.91f,0,1.74f,1.82f,2.5f,wall);}
            } else if(n==38) {
                for(int j=-1;j<=1;j++){
                    float z=((i+j+2)%2==0?.27f:-.27f);
                    if(i==floors-1 && floors>=4 && j==-1){
                        Box(j*2.61f,.10f,z,2.54f,.18f,5.42f,"91947c");
                        M04Planter(j*2.61f,.33f,z+1.98f,2.03f);
                        for(int side=-1;side<=1;side+=2)Box(j*2.61f+side*1.18f,.42f,z,.13f,.64f,5.20f,M04Steel);
                        continue;
                    }
                    Bevel(j*2.61f,.93f,z,2.57f,1.85f,5.42f,j==0?M04Pine:wall);
                    Pane(j*2.61f,1,z+2.72f,2.12f,1.05f,.06f);Box(j*2.61f,1.65f,z+2.73f,2.56f,.18f,.25f,j==0?M04Clay:M04Steel);
                    if(i==floors-1)Box(j*2.61f,1.88f,z,2.45f,.12f,5.31f,roof);
                }
            } else Box(0,.92f,0,w,1.84f,d,wall);
            for(int s=-1;s<=1;s+=2) {
                float gh=block.Window=="full_height"?1.47f:.98f;
                if(n!=38)Pane(0,.98f,s*(d/2+.018f),w-.28f,gh,.05f);
                if(!(n==38 && i==floors-1 && floors>=4 && s==-1))Pane(s*(w/2+.02f),1,0,.055f,gh,d-.48f);
                if(n==32)for(int j=-1;j<=1;j++) {
                    float x=j*2.45f,z=s*2.98f;
                    Beam(new(x-.92f,.10f,z),new(x,1.78f,z),.17f,.21f,M04Pine);
                    Beam(new(x+.92f,.10f,z),new(x,1.78f,z),.17f,.21f,M04Pine);
                }
                if(n==33)for(int j=-3;j<=3;j++)Box(j*1.02f,.93f,s*2.88f,.42f,1.73f,.38f,j%2==0?M04Clay:"af856a",j%2==0?18:-18);
                if(n==36)for(int bank=-1;bank<=1;bank++)for(int j=0;j<4;j++){
                    float angle=bank==0?30:12;
                    Piece(Form.Block,bank*2.52f,.43f+.36f*j,s*2.52f,2.38f,.11f,.62f,bank==0?"a9885b":M04Pine,0,s*angle);
                }
                if(n==39 && !sky)Box(s*2.54f,.93f,d/2+.06f,.18f,M04Storey,.19f,Cream);
                if(n==40)for(int j=-1;j<=1;j++)Box(j*2.58f,1,s*2.92f,.33f,1.88f,.28f,M04Steel);
            }
            if(n!=33 && n!=38) Box(0,1.82f,0,w+.18f,.14f,d+.18f,n==39&&sky?Brass:n==32?Cedar:n==40?M04Steel:roof);
            if(n==34 && i<4)for(int j=0;j<3;j++)Box(0,.51f+j*.43f,d/2+.09f,w+.35f,.14f,.34f,j==1?M04Clay:Cream);
            if(n==35)for(int j=-1;j<=1;j++)Beam(new(j*2.4f-.79f,.2f,2.9f),new(j*2.4f+.79f,1.72f,2.9f),.15f,.18f,M04Pine);
            if(i==0 && n!=33){Box(-1.55f,.78f,d/2+.054f,1.35f,1.53f,.1f,Iron);Box(-1.55f,1.62f,d/2+.23f,1.83f,.13f,.78f,n==40?Brass:Cream);}
            M04ExteriorDetail(n,i,floors,w,d,quiet);
            if(i==floors-1) M04Crown(n,w,d,roof);
            _frame=saved;
            void Pane(float x,float h,float z,float width,float height,float depth)=>Piece(quiet?Form.Block:Form.Pane,x,h,z,width,height,depth,quiet?"485452":glass);
        }
        return true;
    }

    // Roof kit in coordinates relative to the last slab. Large features survive the macro LOD.
    private void M04Crown(int n,float w,float d,string roof)
    {
        const float y=M04Storey;
        switch(n){
            case 31: // asymmetrical folds drain into a central valley
                for(int s=-1;s<=1;s+=2){Piece(Form.Block,0,y+.35f,s*1.55f,8.65f,.22f,3.2f,"687e72",0,-s*11);for(int j=-1;j<=1;j++)Beam(new(j*3.5f,.12f,s*2.52f),new(j*3.5f,y+.54f,s*2.98f),.18f,.2f,Cedar);}break;
            case 32:
                for(int j=-1;j<=1;j++)Piece(Form.Wedge,j*2.59f,y+.46f,0,5.99f,.94f,2.64f,"946956",90);break;
            case 33:
                for(int s=-1;s<=1;s+=2){Box(0,y,s*2.03f,w+.15f,.24f,1.77f,roof);Box(s*3.03f,y,0,1.88f,.24f,2.46f,roof);Box(0,y+.18f,s*1.25f,5.24f,.32f,.12f,Cream);}break;
            case 34:
                Box(.85f,y+.57f,0,2.55f,1.12f,3.5f,M04Steel);for(int j=0;j<3;j++)Box(.1f+j*.71f,y+1.23f,0,.22f,.27f,3.72f,Cream);break;
            case 35:
                for(int j=-1;j<=1;j++)for(int s=-1;s<=1;s+=2){float x=j*2.46f,z=s*1.24f;Box(x,y+.21f,z,.24f,.4f,1.43f,M04Pine);Piece(Form.Block,x,y+.52f,z,2.29f,.13f,2.15f,"425f70",0,11);if(_lod>0)Piece(Form.Block,x,y+.595f,z,.045f,.025f,2.14f,"a2b7ae",0,11);}break;
            case 36:
                Piece(Form.Block,0,y+.28f,0,7.88f,.2f,5.43f,"889783",0,5);Box(1.9f,y+.65f,-.65f,1.75f,.71f,1.38f,M04Steel);Box(1.9f,y+1.04f,-.65f,2.06f,.13f,1.63f,Cream);break;
            case 37:
                for(int j=-2;j<=2;j++){float x=j*1.56f;Piece(Form.Wedge,x,y+.48f,0,6.13f,.98f,1.54f,"a0adab",90);if(_lod>0)Box(x,y+.99f,0,.12f,.09f,6.18f,M04Steel);}for(int s=-1;s<=1;s+=2)Box(s*3.93f,.99f,0,.19f,2f,5.86f,M04Steel);break;
            case 38:break; // Each module already carries its own cap.
            case 39:
                Box(0,y+.76f,0,4.76f,1.54f,3.7f,M04Steel);for(int s=-1;s<=1;s+=2)Box(s*2.85f,y+1.08f,0,.34f,2.2f,d,Cream);break;
            case 40:
                for(int s=-1;s<=1;s+=2){for(int leg=-1;leg<=1;leg+=2)Beam(new(s*2.78f,y,leg*1.73f),new(s*2.58f,y+1.39f,leg*1.47f),.25f,.31f,M04Steel);Box(s*2.58f,y+1.37f,0,.34f,.22f,4.25f,Brass);}Box(0,y+1.49f,.44f,5.66f,.27f,.56f,Brass);Box(.89f,y+1.21f,.44f,.67f,.44f,.62f,Iron);break;
        }
    }

    private void PresetDSignature(string id, CampusSurveyView v, Func<CampusPoint,double,Vector3> at)
    {
        if(!int.TryParse(id.AsSpan(2),out int n)||n is <31 or >40)return;
        M04SurveyEnvelope(n, v, at);
    }
}
