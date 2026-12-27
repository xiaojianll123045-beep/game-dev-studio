using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

internal partial class CampusView
{
    private void Tree(float x,float z,float size,int variant)
    {
        var previous=_frame;_frame*=At(x,-.48f,z,variant*53,size);
        if(M09Region!="EA" && !(_snapshot.Climate.Leaves && M09Region=="EU")) {
            M09StreetTree(M09Region,variant);_frame=previous;return;
        }
        Disc(0,1.03f,0,.28f,2.04f,.28f,"6b503d");
        bool upright = variant % 3 == 1;
        Beam(new(0,1.08f,0),new(-.57f,2.1f,.22f),.15f,.15f,"785a40");
        Beam(new(0,1.42f,0),new(upright ? .39f : .64f,2.25f,0),.14f,.14f,"785a40");
        if (_snapshot.Climate.Leaves) {
            for (int i=0;i<5;i++) Piece(Form.Crown,(i%3-1)*.42f,.05f,(i/3-.5f)*.48f,.32f,.04f,.21f,i%2==0?"ae703d":"bc914f",i*47);
            if (variant%2==0) { _frame=previous; return; }
        }
        string region = M09Region;
        bool ochre=_snapshot.Climate.Leaves || variant%5==0;
        if (region == "EA" || region == "AU" || (region == "NA" && upright)) {
            if (region == "NA") {
                for (int tier=0;tier<3;tier++) {
                    float span=2.05f-tier*.47f;
                    Custom("m09.fir",()=>Profile(7,(-.5f,.37f,0),(-.38f,.5f,.1f),(.5f,.025f,0)),0,1.72f+tier*.66f,0,span,1.52f,span,tier==0?"456b60":tier==1?"577e69":"719174",tier*24);
                }
            } else {
                // Spreading, tiered pine or a loose silver-green eucalyptus crown.
                bool pine=region=="EA";
                for(int i=0;i<4;i++) {
                    float a=i*2.4f, r=i==3?.08f:.69f;
                    float dx=MathF.Cos(a)*r, dz=MathF.Sin(a)*r, top=1.82f+i*.36f;
                    Beam(new(0,top-.66f,0),new(dx,top,dz),.13f,.14f,pine?"76523a":"b69c78");
                    Piece(Form.Crown,dx,top+.18f,dz,pine?1.72f:1.25f,pine?.78f:1.52f,1.31f,i%2==0?(pine?"416f59":"728e7d"):(pine?"668860":"9da580"),i*37);
                }
            }
            _frame=previous; return;
        }
        if (upright) {
            // An upright crown leaves a view of the floor behind the street trees.
            Piece(Form.Crown, 0, 2.28f, 0, 1.28f, 2.65f, 1.18f, "567865", 18);
            Piece(Form.Crown, -.38f, 2.08f, .15f, .83f, 1.60f, .86f, "829568", -20);
        } else {
            Piece(Form.Crown, 0, 2.54f, 0, 1.88f, 2.04f, 1.78f, ochre ? "b79846" : "648667", 16);
            Piece(Form.Crown, -.61f, 2.08f, .29f, 1.35f, 1.33f, 1.22f, ochre ? "be9d50" : "799468", 34);
            Piece(Form.Crown, .57f, 2.2f, -.17f, 1.55f, 1.61f, 1.43f, ochre ? "d1ab54" : "497a67", -16);
        }
        _frame=previous;
    }
    private void PotPlant()
    {
        Disc(.04f,.18f,.04f,.65f,.045f,.57f,"918777");Bevel(0,.39f,0,.48f,.47f,.47f,"b1704d");Disc(0,.63f,0,.49f,.07f,.49f,"594c3a");
        for(int i=0;i<6;i++) {float a=i*Mathf.Tau/6;Piece(Form.Crown,Mathf.Sin(a)*.15f,.88f+(i%2)*.09f,Mathf.Cos(a)*.15f,.20f,.62f,.30f,i%2==0?"49765c":"74965d",i*60,28);}
    }
    private void Grounds(CampusRenderSnapshot s)
    {
        Box(14,-1.13f,4,600,.32f,600,s.Climate.Snow?"d7dfdb":"718978");
        int groups=Math.Max(1,(s.Blocks.Length+4)/5);float rear=s.Storeys>1?-13-(groups-1)*9:-6;
        float right=s.Storeys>1?Math.Max(39,29+(Math.Min(5,s.Blocks.Length)-1)*10+6):30;
        if (s.Cloud) right=Math.Max(right,34+4.5f*(Math.Min(4,s.Plant.CloudHalls)+(s.Plant.GridBlocked?1:0)));
        if (s.Fab || s.Chip) rear=Math.Min(rear,-13);
        float w=right+16,d=17.3f-rear;
        Box((right-16)/2,-.75f,(17.3f+rear)/2,w,.66f,d,"6a8172");
        Box((right-16)/2,-.47f,(17.3f+rear)/2,w-.9f,.13f,d-.85f,"899677");
        Box(12,-.062f,7,24.65f,.37f,14.65f,"8e7c65");Box(12,.075f,7,24.15f,.15f,14.15f,"c9baa0");
        for(int i=0;i<=12;i++) Box(i*2,.153f,7,.024f,.008f,14,"a89c88");
        for(int i=0;i<=7;i++) Box(12,.154f,i*2,24,.008f,.024f,"a89c88");
        Box(12,.164f,7,24,.02f,1.74f,"a2aba2");
        for(int k=0;k<2;k++) Box(12,.178f,6.16f+k*1.68f,24,.012f,.065f,"f2db9d");
        if(s.Storeys>1){
            Box(26,-.37f,6.75f,1.86f,.13f,19.9f,"c8c0aa");
            for(int i=0;i<s.Blocks.Length;i++){
                int column=i%5,row=i/5;float x=29+column*10,z=-3-row*9;
                Box(x,-.35f,z+4.3f,10,.14f,1.32f,"bdb79f");
                for(int j=0;j<4;j++)Box(x-3.9f+j*2.45f,-.27f,z+4.3f,.03f,.025f,1.30f,"999a87");
                if(column==0 || column==4)Tree(x-4.5f,z+2.9f,.64f,1+i);
            }
            for(int i=0;i<4;i++){
                float x=4+i*5.3f;Bevel(x,-.16f,-3.7f,3.89f,.46f,1.20f,"a39880");
                Box(x,.07f,-3.7f,3.60f,.09f,.98f,"695b47");
                for(int j=0;j<3;j++) {
                    float dx=x-1.16f+j*1.16f;
                    Piece(Form.Crown,dx,.32f,-3.7f,1.30f,.65f,.92f,j==1?"85996b":"62896a",i*17+j*38);
                    if(_lod>0) for(int k=0;k<3;k++) Piece(Form.Crown,dx-.29f+k*.27f,.56f+k%2*.12f,-3.59f-k*.07f,.23f,.30f,.22f,i%2==0?"bba2ab":"d8bd77",k*51);
                }
            }
        }
        float roadCenter=(right-16)/2;
        M09Frontage(s, rear, right);
        Box(roadCenter,-.57f,20,w+6,.22f,4.0f,M09RoadTone(s.Year));Box(roadCenter,-.41f,17.52f,w+6,.22f,.98f,"c9c4ad");
        for(float x=-17;x<right+2;x+=4) Box(x,-.452f,20,1.65f,.014f,.089f,"ebd59f");
        for(int i=0;i<6;i++)Box(6.5f,-.451f,18.42f+i*.59f,1.85f,.014f,.24f,"dfd5b9");
        StreetEntrance(6.5f);
        for (int i = 0; i < 5; i++) {
            float x = -7 + i * 8.6f;
            if (x > right - 1) break;
            Disc(x, -.39f, 15.65f, 1.57f, .10f, 1.57f, "b9ae92");
            Disc(x, -.334f, 15.65f, 1.31f, .04f, 1.31f, "756d55");
            Tree(x, 15.65f, .82f + i % 2 * .20f, i + 1);
        }
        for(int i=0;i<4;i++)Tree(-4.1f,1.1f+i*3.85f,.96f+(i%2)*.23f,3+i);
        M09Pavement(roadCenter,w+6,s.Year);
        for(float x=-8;x<right;x+=12.5f) M09Lamp(x,s.Year);
    }
    private void StreetEntrance(float x)
    {
        // The pavement meets the public crossing, then rises to the exposed edge of the floor.
        Box(x, -.36f, 15.70f, 4.28f, .16f, 2.80f, "c4b89e");
        for (int step = 0; step < 3; step++) {
            float height = .14f * (step + 1);
            Box(x, -.28f + height / 2, 15.20f - step * .36f, 3.24f, height, .37f, "dbccad");
        }
        for (int side = -1; side <= 1; side += 2) {
            float center = x + side * 2.18f;
            M09GatePier(center,_snapshot.Year);
            Bevel(center, -.17f, 15.42f, .82f, .49f, 1.94f, "aa947a");
            Bevel(center, .07f, 15.42f, .88f, .10f, 2.01f, Cream);
            Bevel(center,.14f,15.42f,.74f,.085f,1.82f,"695e48");
            for(int j=0;j<4;j++) {
                float z=14.78f+j*.42f;
                Piece(Form.Crown,center,.32f,z,.65f,.43f,.52f,j%2==0?"54795c":"889757",j*49);
                if(_lod==2) Piece(Form.Crown,center+.12f*side,.49f,z,.24f,.14f,.21f,j%2==0?"cc9854":"b87967",j*71);
            }
            Beam(new(center-side*.53f,.49f,15.72f),new(center-side*.53f,.77f,14.54f),.062f,.08f,Brass);
            foreach(float z in new[]{14.56f,15.69f}) Disc(center-side*.53f,.17f,z,.064f,z<15?1.16f:.70f,.064f,Iron);
        }
    }
}
