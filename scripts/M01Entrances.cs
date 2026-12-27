using Godot;
using System;

internal partial class CampusView
{
    // The portal is centred on a real exterior opening. Its central lane stays clear below the canopy.
    private void M01Portal(string id,float clear,float h,int wing)
    {
        float span=Math.Max(2.45f,clear+.95f),post=span*.5f;
        switch(id){
        case "BP01":
            Box(0,.025f,.51f,span+.45f,.07f,1.34f,"9f8768");
            foreach(int side in new[]{-1,1}){Box(side*post,h*.48f,.91f,.16f,h*.96f,.16f,Cedar);
                Beam(new(side*post,h*.72f,.91f),new(side*(post-.34f),h*.94f,.91f),.10f,.11f,Cedar);}
            Piece(Form.Wedge,0,h+.30f,.49f,1.66f,.62f,span+.52f,M01Slate,90);break;
        case "BP02":
            M01Canopy(id,0,h,.60f,span+1.0f,1.67f);
            foreach(int side in new[]{-1,1}){Box(side*post,h*.48f,.10f,.21f,h*.96f,.27f,"496654");
                Box(side*post,h*.14f,.10f,.35f,h*.28f,.39f,M01Stone);}
            Box(0,h-.12f,1.36f,span+1.0f,.19f,.13f,"4d715c");break;
        case "BP03":
            foreach(int side in new[]{-1,1})Box(side*post,h*.49f,.12f,.22f,h,.31f,Cream);
            // Seen from below, the lifted sectional door projects above its guides.
            for(int i=0;i<4;i++)Box(0,h+.02f+i*.045f,.19f+i*.28f,span,.12f,.26f,"baab86");
            Box(0,h+.26f,.15f,span+.45f,.23f,.53f,M01Sage);break;
        case "BP04":
            foreach(int side in new[]{-1,1}){Box(side*post,h*.42f,.10f,.42f,h*.84f,.49f,"9d6956");
                for(int j=0;j<3;j++)Box(side*post,h*(.14f+.25f*j),.15f,.46f,.135f,.56f,M01Stone);}
            M01Arch(0,h*.81f,.12f,span+.39f,h*.36f,.53f,M01Stone);Box(0,h*1.15f,.17f,.32f,.29f,.60f,Cream);break;
        case "BP05":
            Box(0,h,.54f,span+1.04f,.29f,1.65f,M01Stone);Box(0,h-.17f,.59f,span+.75f,.09f,1.56f,Iron);
            foreach(int side in new[]{-1,1})Piece(Form.Block,side*(post+.15f),h*.47f,.84f,.37f,h*.98f,.48f,"a4a899",0,0,-side*8);break;
        case "BP06":
            Box(0,h,.62f,span+1.1f,.33f,1.83f,M01Copper);Box(0,h+.19f,.62f,span+1.14f,.085f,1.86f,Cream);
            foreach(int side in new[]{-1,1}){Box(side*post,h*.47f,.09f,.27f,h*.94f,.38f,Iron);
                Disc(side*(post+.24f),.43f,1.06f,.18f,.86f,.18f,Brass);Disc(side*(post+.24f),.55f,1.06f,.19f,.14f,.19f,Iron);}break;
        case "BP07":
            foreach(int side in new[]{-1,1}){Disc(side*(post+.13f),h*.49f,.82f,.40f,h*.98f,.40f,M01Stone);
                Box(side*(post+.13f),.13f,.82f,.56f,.26f,.60f,"aa9a7c");Box(side*(post+.13f),h-.10f,.82f,.56f,.19f,.60f,Cream);}
            Piece(Form.Wedge,0,h+.38f,.55f,1.53f,.76f,span+1.05f,M01Sage,90);Box(0,h,.54f,span+1.05f,.20f,1.53f,Cream);break;
        case "BP08":
            // Iron sliding door parked beside the opening; the overhead track spans both bays.
            Box(0,h+.15f,.18f,span*1.72f,.14f,.28f,Iron);
            Box(post+.58f,h*.48f,.20f,1.06f,h*.96f,.15f,"a16c4d");
            Beam(new(post+.10f,.18f,.30f),new(post+1.05f,h*.88f,.30f),.11f,.07f,Iron);
            Box(0,h,.67f,span+.40f,.13f,1.73f,"788a80");break;
        case "BP10":
            Box(0,h,.56f,span+.92f,.22f,1.68f,wing==0?M01Sage:wing==1?M01Copper:Brass);
            foreach(int side in new[]{-1,1}){Box(side*post,h*.46f,.78f,.22f,h*.93f,.40f,M01Stone);Box(side*post,.25f,.78f,.37f,.50f,.48f,"7f9385");}break;
        }
    }

    private void M01Dormer(float x,float y,float z,float size,bool quiet=false)
    {
        Box(x,y+.26f*size,z,.97f*size,.66f*size,.77f*size,"caba96");
        M01Sash(x,y+.06f*size,z+.40f*size,.65f*size,.44f*size,"705842","8fa69c",quiet);
        Piece(Form.Wedge,x,y+.71f*size,z,.97f*size,.39f*size,1.21f*size,M01Slate,90);
    }
    private void M01ClockTower(float x,float y,float z,float k)
    {
        var saved=_frame;_frame=saved*At(x,y,z,0,k);
        Box(0,.42f,0,1.44f,.84f,1.37f,"b29d7e");Box(0,.89f,0,1.65f,.15f,1.55f,Cream);
        foreach(int side in new[]{-1,1}){Box(side*.53f,1.29f,0,.18f,.73f,.90f,M01Stone);}
        Box(0,1.32f,0,.91f,.80f,.84f,Iron);
        for(int j=0;j<3;j++)Box(0,1.09f+.18f*j,.44f,.90f,.08f,.08f,M01Sage);
        Box(0,1.97f,0,1.48f,.72f,1.33f,M01Stone);
        foreach(int rotation in new[]{0,90}){var local=_frame;_frame=local*At(0,0,0,rotation);
            Piece(Form.Column,0,2.00f,.73f,.65f,.10f,.65f,Iron,0,90);Piece(Form.Column,0,2,.80f,.53f,.045f,.53f,Cream,0,90);
            Box(0,2.09f,.835f,.049f,.20f,.04f,Iron);Box(.08f,2,.835f,.16f,.047f,.04f,Iron);_frame=local;}
        Box(0,2.39f,0,1.69f,.16f,1.61f,M01Sage);
        Custom("m01.hipped_cap",M01Hip,0,2.87f,0,1.72f,.85f,1.65f,"57776c");Disc(0,3.44f,0,.12f,.38f,.12f,Brass);_frame=saved;
    }
    private static Mesh M01Hip()
    {
        using var s=new SurfaceTool();s.Begin(Mesh.PrimitiveType.Triangles);
        Vector3[] corners=[new(-.5f,-.5f,-.5f),new(.5f,-.5f,-.5f),new(.5f,-.5f,.5f),new(-.5f,-.5f,.5f)];
        void Tri(Vector3 a,Vector3 b,Vector3 c){var n=(c-a).Cross(b-a).Normalized();foreach(var p in new[]{a,b,c}){s.SetNormal(n);s.AddVertex(p);}}
        for(int i=0;i<4;i++)Tri(corners[i],corners[(i+1)%4],new(0,.5f,0));
        Tri(corners[0],corners[2],corners[1]);Tri(corners[0],corners[3],corners[2]);return s.Commit();
    }
    private void M01Tank(float x,float y,float z,float k)
    {
        var saved=_frame;_frame=saved*At(x,y,z,0,k);
        foreach(int a in new[]{-1,1})foreach(int b in new[]{-1,1})Box(a*.47f,.52f,b*.44f,.13f,1.04f,.13f,Iron);
        foreach(int b in new[]{-1,1})Beam(new(-.47f,.10f,b*.44f),new(.47f,1,b*.44f),.09f,.09f,Iron);
        Disc(0,1.43f,0,1.63f,1.19f,1.63f,"986848");
        foreach(float yBand in new[]{.94f,1.53f,1.96f})Disc(0,yBand,0,1.67f,.09f,1.67f,Iron);
        Disc(0,2.09f,0,1.77f,.15f,1.77f,M01Slate);_frame=saved;
    }
    private void M01CoolingPlant(float x,float y,float z,float k)
    {
        var saved=_frame;_frame=saved*At(x,y,z,0,k);
        foreach(int side in new[]{-1,1}){
            float sx=side*.81f;Disc(sx,.22f,0,1.38f,.44f,1.38f,"7c8c84");
            Disc(sx,.69f,0,1.16f,.72f,1.16f,"bbc2af");Disc(sx,1.12f,0,1.38f,.18f,1.38f,M01Stone);Disc(sx,1.24f,0,1.06f,.07f,1.06f,Iron);
            if(_lod>0)for(int blade=0;blade<3;blade++)Box(sx,1.29f,0,.89f,.06f,.12f,"8d9c94",blade*60);
        }
        Box(0,.42f,.53f,2.17f,.28f,.28f,"778c85");_frame=saved;
    }
    private void M01Copings(float y,float w,float d,string color)
    {
        Box(0,y,-d/2,w,.19f,.34f,color);Box(0,y,d/2,w,.19f,.34f,color);
        foreach(int side in new[]{-1,1})Box(side*w/2,y,0,.34f,.19f,d,color);
    }
}
