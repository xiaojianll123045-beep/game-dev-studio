using Godot;
using System;

internal partial class CampusView
{
    // Corrugated hood section. The hollow underside is visible from the elevated campus camera.
    private static Mesh M04VaultMesh()
    {
        using var tool=new SurfaceTool();tool.Begin(Mesh.PrimitiveType.Triangles);
        Vector3 Point(int step,float r,float z){float a=Mathf.Pi*step/10;return new(Mathf.Cos(a)*r,Mathf.Sin(a)*r,z);}
        void Quad(Vector3 a,Vector3 b,Vector3 c,Vector3 d){
            Vector3 normal=(c-a).Cross(b-a).Normalized();
            foreach(Vector3 vertex in new[]{a,b,c,a,c,d}){tool.SetNormal(normal);tool.AddVertex(vertex);}
        }
        for(int i=0;i<10;i++){
            Vector3 a=Point(i,.5f,-.5f),b=Point(i+1,.5f,-.5f),c=Point(i+1,.5f,.5f),d=Point(i,.5f,.5f);
            Vector3 ia=Point(i,.43f,-.5f),ib=Point(i+1,.43f,-.5f),ic=Point(i+1,.43f,.5f),id=Point(i,.43f,.5f);
            Quad(d,c,b,a);Quad(ia,ib,ic,id);Quad(a,b,ib,ia);Quad(id,ic,c,d);
            if(i==0)Quad(ia,id,d,a);if(i==9)Quad(b,c,ic,ib);
        }
        return tool.Commit();
    }
    private void M04Vault(float x,float y,float z,float span,float rise,float length,string tint){
        Custom("m04.ribbed-vault",M04VaultMesh,x,y,z,span,2*rise,length,tint);
    }
    private void M04RoofEdge(int n,float width,float depth){
        float z=-depth*.5f;
        switch(n){
            case 31:
                // Collector,strainer and two rainwater barrels at the end of the valley gutter.
                Box(-width*.30f,3.19f,z,4.7f,.3f,1.52f,"507469");
                for(int s=-1;s<=1;s+=2){float x=-width*.3f+s*1.25f;Disc(x,1.12f,z-.99f,1.48f,2.2f,1.48f,"6d8b7e");Disc(x,2.26f,z-.99f,1.56f,.15f,1.56f,Iron);}
                break;
            case 32:
                for(int s=-1;s<=1;s+=2){float x=s*width*.32f;Piece(Form.Wedge,x,3.92f,z,1.86f,1.31f,3.17f,"97644c",90);Box(x,3.18f,z,3.15f,.20f,1.88f,Cedar);}break;
            case 33:
                for(int s=-1;s<=1;s+=2){float x=s*width*.31f;Box(x,3.53f,z,3.48f,.32f,1.86f,"847b70");M04Vault(x,3.70f,z,3.42f,1.30f,1.83f,"a57159");M04Vault(x,3.70f,z+.92f,3.51f,1.36f,.18f,Cream);}break;
            case 34:
                for(int s=-1;s<=1;s+=2){float x=s*width*.31f;Box(x,3.54f,z,3.48f,.72f,1.55f,"5e7276");for(int j=-1;j<=1;j++)Box(x+j*.93f,4.07f,z,.29f,.39f,1.72f,Cream);}break;
            case 35:
                for(int s=-1;s<=1;s+=2){float x=s*width*.29f;Beam(new(x-1,3.42f,z),new(x+1,4.30f,z),.25f,.44f,M04Pine);M04Solar(x,4.32f,z,3.64f,2.29f);}break;
            case 36:
                for(int j=-1;j<=1;j++){float x=j*width*.25f;Box(x,3.57f,z,1.67f,.56f,1.45f,"84927d");M04Chimney(x,3.82f,z);}break;
            case 37:
                Box(0,3.31f,z,width*.63f,.76f,1.53f,M04Steel);Piece(Form.Pane,0,3.42f,z+.79f,width*.57f,.47f,.08f,"adc2b8");Box(0,3.81f,z,width*.68f,.18f,1.86f,Cream);break;
            case 38:
                for(int j=-1;j<=1;j++){float x=j*width*.31f;Box(x,3.40f,z,2.92f,.39f,1.68f,M04Steel);M04Vault(x,3.59f,z,2.76f,.75f,1.52f,"87a3a2");}break;
            case 39:
                for(int s=-1;s<=1;s+=2){float x=s*(width*.5f-.57f);Box(x,2.55f,z,.82f,5.1f,1.34f,Cream);Box(x-s*1.66f,3.92f,z,3.34f,.29f,1.31f,Brass);}break;
            case 40:
                for(int s=-1;s<=1;s+=2)Box(s*width*.18f,2.1f,z,.49f,4.2f,1.11f,M04Steel);
                Box(0,4.28f,z,width*.41f,.47f,.69f,Brass);M04Hoist(width*.10f,4.02f,z);break;
        }
    }
}
