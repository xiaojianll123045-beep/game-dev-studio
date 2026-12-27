using Godot;
using System;

internal partial class CampusView
{
    // A masonry half-ring in the XY plane. The opening remains clear between the spring points.
    private static Mesh M01ArchMesh()
    {
        using var st=new SurfaceTool(); st.Begin(Mesh.PrimitiveType.Triangles);
        static Vector3 Point(float a,float r,float z)=>new(Mathf.Cos(a)*r,Mathf.Sin(a)*r,z);
        void Quad(Vector3 a,Vector3 b,Vector3 c,Vector3 d,Vector3 normal){foreach(var p in new[]{a,c,b,a,d,c}){st.SetNormal(normal);st.AddVertex(p);}}
        for(int i=0;i<12;i++){
            float a=i*Mathf.Pi/12,b=(i+1)*Mathf.Pi/12;
            var p=Point(a,.5f,.5f);var q=Point(b,.5f,.5f);var r=Point(b,.38f,.5f);var s=Point(a,.38f,.5f);
            var dz=Vector3.Back;var normal=Point((a+b)/2,1,0);
            Quad(p,q,r,s,dz);Quad(s-dz,r-dz,q-dz,p-dz,-dz);
            Quad(q,p,p-dz,q-dz,normal);Quad(s,r,r-dz,s-dz,-normal);
            if(i==0)Quad(p,s,s-dz,p-dz,Vector3.Down);
            if(i==11)Quad(r,q,q-dz,r-dz,Vector3.Down);
        }
        return st.Commit();
    }
    private void M01Arch(float x,float spring,float z,float w,float rise,float depth,string color)
        =>Custom("m01.masonry_arch",M01ArchMesh,x,spring,z,w,rise*2,depth,color);

    private void M01Sash(float x,float baseY,float z,float w,float h,string wood,string glass,bool quiet=false)
    {
        Box(x,baseY+h*.5f,z,w,h,.14f,wood);
        Piece(quiet?Form.Block:Form.Pane,x,baseY+h*.5f,z+.084f,w*.89f,h*.86f,.055f,quiet?"354448":glass);
        if(_lod>0){Box(x,baseY+h*.5f,z+.12f,.055f,h*.86f,.06f,wood);Box(x,baseY+h*.60f,z+.12f,w*.89f,.055f,.06f,wood);}
    }

    // Each wall bay is composed in a local street-facing frame. Foreground walls are cut low,
    // so a full-height profile can run along the far elevation without concealing the desks.
    private void M01SurveyBay(string id,float x,float w,float h,bool far,int storey,int wing)
    {
        const float z=.14f;
        float pier=x-w*.48f;
        switch(id){
        case "BP01": // Painted weatherboards, paired shutters and a timber sill.
            Box(x,h*.26f,z,w,h*.52f,.24f,"b49c77");
            for(int i=0;i<3;i++)Box(x,h*(.10f+.17f*i),z+.13f,w,.10f,.085f,i==1?"d0b78e":"bc9e76");
            M01Sash(x,h*.46f,z+.09f,w*.56f,h*.52f,"624a37","adc4b1");
            foreach(int side in new[]{-1,1})Box(x+side*w*.35f,h*.71f,z+.11f,w*.13f,h*.52f,.16f,M01Sage);
            Box(pier,h*.50f,z,.18f,h,.32f,Cedar);Box(x,h,z,w,.17f,.45f,"5f5245");break;
        case "BP02": // Cast-iron shop fronts below the upper brick street wall.
            Box(x,h*.19f,z,w,h*.38f,.30f,storey==0?M01Sage:"a56852");
            M01Sash(x,h*.34f,z,w*.83f,h*.57f,"5c6352","b9c8ac");
            Box(pier,h*.53f,z+.09f,.26f,h*1.06f,.37f,storey==0?"466d60":"a65f48");
            Box(x,h*.98f,z,w,.22f,.45f,M01Stone);
            if(storey==0){Piece(Form.Block,x,h*1.03f,z+.33f,w,.12f,.91f,"538671",0,13);
                if(_lod>0)for(int j=-1;j<=1;j++)Piece(Form.Block,x+j*w*.33f,h*1.03f+.07f,z+.33f,w*.11f,.022f,.91f,Cream,0,13);
            }else {M01Arch(x,h*.79f,z+.11f,w*.80f,h*.30f,.25f,"cba17e");Box(x,h*.33f,z,w*.86f,.14f,.43f,Cream);}break;
        case "BP03": // Board-and-batten sidewall, exposed king-post truss on the rear wall.
            Box(x,h*.38f,z,w,h*.76f,.22f,"8e9e89");
            for(int i=-1;i<=1;i++)Box(x+w*i*.33f,h*.38f,z+.12f,.075f,h*.76f,.075f,"bac4a8");
            M01Sash(x,h*.49f,z+.17f,w*.68f,h*.36f,"ede0bc","9cb4aa");
            Box(x,h*.90f,z,w,.16f,.31f,Cream);
            if(far){Beam(new(x-w*.49f,h*.92f,z),new(x,h*1.30f,z),.16f,.18f,Cedar);Beam(new(x,h*1.30f,z),new(x+w*.49f,h*.92f,z),.16f,.18f,Cedar);Box(x,h*1.12f,z,.13f,h*.38f,.15f,Cedar);}break;
        case "BP04": // Rusticated plinth, recessed multi-light sash and a segmental brick arch.
            Box(x,h*.21f,z,w,h*.42f,.31f,"a78a73");Box(x,h*.42f,z,w,.15f,.44f,M01Stone);
            M01Sash(x,h*.46f,z,w*.66f,h*.50f,"5b5146","91aaa3");
            Box(pier,h*.53f,z,w*.22f,h*1.06f,.38f,"a45d47");
            M01Arch(x,h*.90f,z+.12f,w*.79f,h*.19f,.28f,"c28865");Box(x,h*1.07f,z+.19f,.19f,.24f,.33f,M01Stone);
            if(_lod>0)for(int k=0;k<3;k++)Box(pier,h*(.22f+k*.22f),z+.21f,w*.23f,.045f,.04f,"d19a77");break;
        case "BP05": // The machine hall has intake grilles behind deep precast fins.
            Box(x,h*.24f,z,w,h*.48f,.45f,"a3a697");Box(x,h*.72f,z,w,h*.52f,.20f,"475e61");
            for(int j=0;j<3;j++)Box(x,h*(.54f+j*.14f),z+.18f,w*.91f,.08f,.27f,"92a29a");
            Piece(Form.Block,pier,h*.53f,z+.25f,.25f,h*1.06f,.84f,M01Stone,14);Box(x,h*1.06f,z,w,.22f,.83f,"ddd2b9");break;
        case "BP06": // Course blocks, high prismatic glazing and a continuous service red fascia.
            Box(x,h*.29f,z,w,h*.58f,.37f,"9d9b89");Box(x,h*.31f,z+.19f,w,.055f,.035f,"676d61");
            Box(x+w*.2f,h*.45f,z+.19f,.05f,h*.24f,.04f,"676d61");M01Sash(x,h*.58f,z,w*.92f,h*.33f,Iron,"9cae99");
            Box(x,h*.99f,z,w,.29f,.60f,M01Copper);Box(x,h*1.09f,z,w,.07f,.64f,Cream);break;
        case "BP07": // Dressed sandstone arcade with block capitals, springers and keystones.
            Box(pier,h*.11f,z,.52f,h*.22f,.56f,"9d947e");Box(pier,h*.42f,z,.34f,h*.66f,.42f,M01Stone);
            Box(pier,h*.73f,z,.53f,.17f,.54f,Cream);M01Arch(x,h*.72f,z,w,h*.39f,.43f,M01Stone);
            Box(x,h*1.08f,z+.06f,.23f,.25f,.49f,Cream);Box(x,h*1.15f,z,w,.14f,.56f,"a59980");break;
        case "BP08": // Brick pier, black workshop sash, a rolled steel header and gusset plate.
            Box(x,h*.17f,z,w,h*.34f,.32f,"985b49");M01Sash(x,h*.31f,z,w*.85f,h*.65f,Iron,"8dafa3");
            Box(pier,h*.49f,z,.33f,h*.98f,.42f,"a76851");Box(x,h,z,w,.19f,.37f,Iron);
            if(far){Beam(new(pier,h,z),new(x+w*.40f,h*1.35f,z),.14f,.15f,Iron);Box(x+w*.40f,h*1.17f,z,.12f,h*.34f,.15f,Iron);}break;
        case "BP09": // Bronze pressure plates and a dark glass spandrel under each vision light.
            Box(x,h*.20f,z,w,h*.40f,.20f,"495c64");Piece(Form.Pane,x,h*.68f,z,w*.96f,h*.57f,.09f,"749ca3");
            Box(pier,h*.51f,z+.11f,.105f,h*1.02f,.24f,"9f8768");Box(x,h*.40f,z+.09f,w,.08f,.18f,"aa9374");
            Box(x,h,z,w,.12f,.32f,Iron);break;
        case "BP10":
            string stripe=wing switch{1=>M01Copper,2=>Brass,_=>M01Sage};
            Box(x,h*.26f,z,w,h*.52f,.29f,"c1c0a9");Piece(Form.Pane,x,h*.72f,z,w*.88f,h*.42f,.10f,"74968f");
            Box(x,h*.49f,z+.09f,w,.16f,.40f,stripe);Box(pier,h*.51f,z,.22f,h*1.02f,.41f,M01Stone);
            Box(x,h,z,w,.17f,wing==0?.87f:.54f,stripe);
            if(wing==2)Beam(new(pier,h*.50f,z+.19f),new(x+w*.40f,h*.93f,z+.19f),.10f,.12f,Iron);break;
        }
    }
}
