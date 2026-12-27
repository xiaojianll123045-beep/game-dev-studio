using Godot;
using System;

internal partial class CampusView
{
    private CampusBlock M05ResolveOwner(CampusBlock block)
    {
        if(block.Division?.StartsWith("unit:",StringComparison.Ordinal)==true)
            for(Node node=GetParent();node!=null;node=node.GetParent())
                if(node is GameManager manager)return block with { Division=manager.M05ExteriorKind(block.Division) };
        return block;
    }
    private static string M05Wall(CampusBlock b) => b.Wall ?? (b.Region,b.Year) switch {
        ("EU", <2010) or (_, <1990) => "brick", ("EM",_) => "precast", ("AU", <2010)=>"timber", (_,>=2000) => "curtain", _ => "block" };
    private static string M05Skin(CampusBlock b) => M05Wall(b) switch {
        "brick" => (b.Variant%3) switch {0=>"a9654e",1=>"9d6656",_=>"b57857"}, "timber"=>"b7895f", "stone"=>"a59a87",
        "block"=>"a8a697", "curtain"=>M05Metal(b), _ => "b8b3a1" };
    private static string M05Glass(CampusBlock b) => b.Glass switch {"single"=>"7d9690","double"=>"5e828a","triple"=>"486d78",_=>b.Year<1990?"738886":M05Profile(b) switch {0=>"658a88",1=>"70888f",2=>"6c8980",3=>"587582",4=>"80918a",_=>"5d7b78"}};
    private static string M05Accent(CampusBlock b) => b.Division switch {"Hardware"=>"ae7844","Fab" or "Chip" or "ArchitectureLab" or "AdvancedPackaging"=>"8fa9a2","Cloud"=>"466c79","Studio" or "Games"=>"a75e41",_=>"93855f"};
    private static string M05RoofKind(CampusBlock b) => b.Roof ?? (b.Year,b.Region) switch {(<2010,"EU")=>"pitched",(>=2020,_)=>"pv",(_,"AU")=>"skylight",_=>"flat"};
    private static float M05WindowHeight(CampusBlock b) => b.Window switch {"casement"=>.90f,"full_height"=>1.54f,"window_wall"=>1.67f,_=>M05Wall(b)=="curtain"?1.49f:1.04f};

    // Extrude the same arch profile for the limestone surround and its recessed fanlight.
    private static Mesh M05ArchMesh()
    {
        var st=new SurfaceTool(); st.Begin(Mesh.PrimitiveType.Triangles);
        Vector2[] p=new Vector2[11]; p[0]=new(-.5f,-.5f); p[1]=new(.5f,-.5f);
        for(int i=0;i<=8;i++){float a=Mathf.Pi*i/8; p[i+2]=new(.5f*Mathf.Cos(a),.12f+.38f*Mathf.Sin(a));}
        for(int i=0;i<p.Length;i++) {
            Vector2 a=p[i],b=p[(i+1)%p.Length]; Vector3 f=new(a.X,a.Y,.5f),g=new(b.X,b.Y,.5f),v=Vector3.Back;
            M05Triangle(st,new(0,0,.5f),g,f,v); M05Triangle(st,new(0,0,-.5f),f-v,g-v,-v);
            var normal=new Vector3(b.Y-a.Y,a.X-b.X,0).Normalized(); M05Triangle(st,f,g,g-v,normal); M05Triangle(st,f,g-v,f-v,normal);
        }
        return st.Commit();
    }
    private static void M05Triangle(SurfaceTool st,Vector3 a,Vector3 b,Vector3 c,Vector3 normal)
    {
        st.SetNormal(normal);st.AddVertex(a);st.SetNormal(normal);st.AddVertex(b);st.SetNormal(normal);st.AddVertex(c);
    }
    private void M05Roof(CampusBlock b,float y,float w,float d)
    {
        string roof=M05RoofKind(b); float sign=(b.Variant&1)==0?1:-1;
        if(roof=="pitched") {
            float h=1.2f+(b.Variant%4)*.13f;
            Piece(Form.Wedge,0,y+h/2,0,w+.16f,h,d+.18f,"965b49");
            Box(0,y+h,0,w+.23f,.13f,.19f,"b47e5d");
            for(int i=0;i<2;i++) { float x=sign*(w*.31f-i*.63f); Box(x,y+h*.85f,-.67f,.36f,1.29f,.42f,M05Skin(b)); Box(x,y+h*.85f+.64f,-.67f,.47f,.16f,.54f,Cream); }
            if(_lod==2) for(int i=1;i<=4;i++) for(int s=-1;s<=1;s+=2) Box(0,y+h*(1-i/5f),s*(d+.18f)*i/10,w+.17f,.052f,.07f,"ab7055");
            return;
        }
        Bevel(0,y+.08f,0,w,.18f,d,"82918a");
        for(int s=-1;s<=1;s+=2){ Box(0,y+.18f,s*(d/2-.06f),w,.27f,.14f,Cream); Box(s*(w/2-.06f),y+.18f,0,.14f,.27f,d,Cream); }
        if(roof=="green_roof") {
            for(int i=-1;i<=1;i++)Bevel(i*w*.28f,y+.27f,0,w*.23f,.26f,d*.8f,i==0?"85955f":"70855d");
        } else if(roof=="pv" || roof=="skylight") {
            for(int i=-1;i<=1;i++) {
                float x=i*w*.29f;
                if(roof=="skylight"){ Box(x,y+.22f,0,w*.18f,.23f,d*.72f,Iron); Piece(Form.Wedge,x,y+.57f,0,d*.72f,.49f,w*.18f,"82a9a4",90); }
                else {Piece(Form.Block,x,y+.40f,0,w*.24f,.12f,d*.68f,"395e71",0,-9); if(_lod>0)Box(x,y+.47f,0,w*.24f,.035f,.05f,"a4b3ad");}
            }
        } else if(b.Division=="Hardware") {
            for(int i=0;i<2;i++)RoofFan(sign*(i-.5f)*1.63f,y+.19f,-1.48f,.91f);
        }
    }
}

public partial class GameManager
{
    internal string M05ExteriorKind(string owner) => CampusDivision(owner)?.Kind.ToString() ?? owner;
}
