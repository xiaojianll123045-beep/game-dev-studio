using Godot;
using System;

internal partial class CampusView
{
    private float M06Elevation=2, M06Enclosure=1;

    // A single modular facing contains the whole bond. Mortar is the darker substrate behind it.
    private static Mesh M06Masonry(int rows,int columns,bool rough)
    {
        using var surface=new SurfaceTool();surface.Begin(Mesh.PrimitiveType.Triangles);
        void Quad(Vector3 a,Vector3 b,Vector3 c,Vector3 d){var normal=(b-a).Cross(c-a).Normalized();foreach(var p in new[]{a,c,b,a,d,c}){surface.SetNormal(normal);surface.AddVertex(p);}}
        for(int r=0;r<rows;r++)for(int col=-1;col<columns;col++){
            float origin=(col+(r%2)*.5f)/columns-.5f;
            float l=Math.Max(-.5f,origin)+.009f/columns, h=Math.Min(.5f,origin+1f/columns)-.055f/columns;
            if(h<=l)continue;
            float low=(float)r/rows-.5f+.035f/rows,high=(float)(r+1)/rows-.5f-.07f/rows;
            float relief=rough?.43f+.065f*Mathf.Sin(r*11+col*3):.5f;
            foreach(int sign in new[]{-1,1}){
                float z=sign*relief;Vector3 a=new(l,low,z),b=new(h,low,z),c=new(h,high,z),d=new(l,high,z);
                if(sign>0)Quad(a,b,c,d);else Quad(b,a,d,c);
                Vector3 inset=new(0,0,-sign*.12f);if(sign>0){Quad(d,c,c+inset,d+inset);Quad(b,b+inset,c+inset,c);}else{Quad(c,d,d+inset,c+inset);Quad(a,a+inset,d+inset,d);}
            }
        }
        return surface.Commit();
    }

    private void M06WallPanel(string kind,float x,float y,float width,float height)
    {
        if(width<=.014f||height<=.01f)return;
        switch(kind){
        case "brick": case "block": case "stone":
            bool brick=kind=="brick",stone=kind=="stone";
            Box(x,y,0,width,height,.22f,brick?"8c7463":stone?"5d655f":"888a79");
            int rows=brick?4:2,cols=width<.7f?1:brick?5:3;
            Custom($"m06.{kind}.{cols}",()=>M06Masonry(rows,cols,stone),x,y,0,width,height,.29f,brick?"a75e44":stone?"8f9281":"b3afa0");break;
        case "timber":
            Box(x,y,0,width,height,.22f,"72553f");
            for(int j=0;j<4;j++)Box(x,y+height*((j+.5f)/4-.5f),0,width,height*.222f,.27f+(j%2)*.018f,j%2==0?"a9774f":"b78c62");break;
        case "curtain":
            Piece(Form.Pane,x,y,0,width,height,.17f,"436f78");Box(x,y-height*.37f,0,width,height*.19f,.20f,"38565d");break;
        default:
            Bevel(x,y,0,width,height,.31f,"a6a799");
            if(_lod>0 && width>.5f)for(int s=-1;s<=1;s+=2)Box(x+s*width*.36f,y+height*.26f,0,.075f,.075f,.316f,"687971");break;
        }
    }

    private void M06Sash(CampusLevelPlan f,float x,float width,float low,float high)
    {
        float h=high-low,mid=(low+high)/2;
        string tint=f.Glass switch{"triple"=>"395c70","double"=>"59888f",_=>"a4bdb4"};
        string frame=f.Glass switch{"triple"=>"39484e","double"=>"6b7774",_=>"ad8c65"};
        float rail=f.Glass switch{"triple"=>.108f,"double"=>.075f,_=>.048f};
        Piece(Form.Pane,x,mid,0,width,h,.08f,tint);
        foreach(int side in new[]{-1,1}){
            Box(x+side*(width-rail)/2,mid,0,rail,h,rail+.11f,frame);
            Box(x,mid+side*(h-rail)/2,0,width,rail,rail+.11f,frame);
        }
        switch(f.Window){
        case "casement":
            // Two hinged leaves over an opaque apron, with an upper transom.
            Box(x,mid,0,.075f,h,.18f,frame);Box(x,high-h*.23f,0,width,.056f,.17f,frame);
            if(_lod==2 && width>.70f)for(int s=-1;s<=1;s+=2)Box(x+s*.085f,low+h*.35f,.10f,.027f,.14f,.032f,Brass);break;
        case "full_height":
            // Overlapping floor-length leaves on twin tracks.
            Piece(Form.Pane,x-width*.235f,mid,.055f,width*.47f,h*.95f,.045f,f.Glass=="single"?"88aaa4":tint);
            Box(x-width*.05f,mid,0,.09f,h,.24f,Iron);Box(x,low+.08f,0,width,.10f,.28f,"9daba2");break;
        default:
            // A fixed panoramic strip with a continuous clerestory.
            Box(x,high-h*.27f,0,width,.072f,.21f,Iron);break;
        }
    }

    private void M06StructureBay(string kind,float x,float bay,float top,int i)
    {
        float left=x-bay/2+.09f;
        switch(kind){
        case "garage":
            Box(left,top*.47f,0,.24f,top*.94f,.46f,"64746f");
            Box(x,top*.26f,0,bay,.24f,.34f,"697972");
            for(int j=0;j<3;j++)Box(x,top*.82f+j*.081f,0,bay*.84f,.045f,.34f,"475e5e");
            for(int n=0;n<2;n++)Box(left,.27f+n*.22f,0,.235f,.135f,.39f,n==0?"c39445":"434e4e");break;
        case "podium":
            Box(x,.20f,0,bay,.40f,.52f,"897662");Box(x,top*.66f,0,bay,.14f,.52f,"cbb491");
            Bevel(left,.27f,0,.38f,.52f,.43f,"93836d");Box(left,top*.54f,0,.22f,top*.85f,.32f,"ab9b80");Box(x,top-.10f,0,bay,.22f,.42f,"bbac90");break;
        case "tower":
            Box(left,top*.54f,0,.15f,top*1.08f,.41f,"486069");
            Beam(new(x-bay*.46f,i%2==0?.16f:top,0),new(x+bay*.46f,i%2==0?top:.16f,0),.10f,.29f,"727f7b");break;
        case "atrium_void":
            Piece(Form.Wedge,x,top+.39f,0,bay*.94f,.78f,.36f,"759895");
            for(int side=-1;side<=1;side+=2)Beam(new(x+side*bay*.48f,top+.08f,0),new(x,top+.83f,0),.09f,.39f,"536a68");
            Box(left,top*.5f,0,.12f,top,.26f,Iron);for(int s=-1;s<=1;s+=2)Beam(new(x,top-.46f,0),new(x+s*bay*.44f,top,0),.08f,.26f,"ac8552");break;
        case "terrace":
            Bevel(x,top+.36f,0,bay*.91f,.28f,.55f,"6f875e");
            Piece(Form.Crown,x,top+.57f,0,Math.Min(bay*.62f,.82f),.43f,.49f,"819567");
            Box(x,.29f,0,bay,.36f,.38f,"89745c");Bevel(x,.52f,0,bay*.95f,.23f,.36f,i%2==0?"6c875e":"81946d");break;
        default: Box(left,top*.5f,0,.14f,top,.29f,"a7a392");break;
        }
    }

    private void M06Eave(string kind,float x,float bay,float height,int index)
    {
        switch(kind){
        case "pitched":
            Piece(Form.Wedge,x,height+.22f,0,bay,.47f,.68f,"9b6047");Box(x,height+.46f,0,bay,.08f,.12f,"754e3e");break;
        case "pv":
            Box(x,height+.045f,0,bay,.09f,.57f,"828e86");Piece(Form.Block,x,height+.27f,0,bay*.94f,.084f,.68f,"354f69",0,24);
            if(_lod>0)for(int s=-1;s<=1;s+=2)Piece(Form.Block,x+s*bay*.18f,height+.314f,0,.032f,.016f,.66f,"8ca5af",0,24);break;
        case "skylight":
            Box(x,height,0,bay,.11f,.55f,Iron);Piece(Form.Wedge,x,height+.24f,0,bay*.96f,.47f,.61f,"8eb5b5");
            Box(x,height+.48f,0,bay,.055f,.08f,Cream);if(_lod>0)Piece(Form.Wedge,x-bay*.45f,height+.25f,0,.095f,.50f,.65f,Iron);break;
        case "green_roof":
            Box(x,height+.09f,0,bay,.18f,.64f,"856d53");Bevel(x,height+.24f,0,bay*.98f,.19f,.61f,"72885b");
            for(int j=0;j<2;j++)Piece(Form.Crown,x+bay*(j*.45f-.21f),height+.39f,0,Math.Min(.57f,bay*.44f),.33f,.46f,(index+j)%2==0?"68815b":"8c9b65");break;
        default:
            Box(x,height,0,bay,.17f,.47f,"b7b2a1");Box(x,height+.115f,0,bay,.065f,.50f,"747e75");break;
        }
    }

    private void M06FinishedSpan(CampusLevelPlan f,float length,bool working,float wallHeight)
    {
        int bays=Math.Clamp((int)Math.Ceiling(length/(f.Window=="casement"?2.65f:3.7f)),1,40);
        float bay=length/bays;
        for(int i=0;i<bays;i++){
            float x=(i+.5f)*bay-length/2;
            float silhouette=f.Structure switch {"garage"=>.78f,"atrium_void"=>1.14f,"terrace"=>.60f,_=>1f};
            float top=wallHeight*silhouette;
            float sill=top*(f.Wall=="curtain"||f.Window=="full_height"?.13f:f.Window=="window_wall"?.32f:.43f);
            float head=top*(f.Wall=="curtain"?.96f:.84f);
            float opening=bay*(f.Wall=="curtain"?.94f:f.Window=="casement"?.64f:.88f);
            M06WallPanel(f.Wall,x,sill/2,bay,sill);
            M06WallPanel(f.Wall,x,(top+head)/2,bay,top-head);
            float pier=(bay-opening)/2;
            for(int side=-1;side<=1;side+=2)M06WallPanel(f.Wall,x+side*(bay-pier)/2,(head+sill)/2,pier,head-sill);
            M06Sash(f,x,opening,sill,head);
            M06StructureBay(f.Structure,x,bay,top,i);
            if(f.InsulationMm>0){
                float t=(float)f.InsulationMm/1000f;
                // Exposed sandwich at the section cut: outer render, mineral wool, inner lining.
                Box(x,top+.04f,0,bay,.09f,.23f+2*t,"c49e58");
                Box(x,sill*.49f,0,bay,.07f+2*t,.28f+t*1.4f,"b99660");
                if(f.InsulationMm>=80) Box(x,sill*.49f+t*.80f,0,bay,.037f,.30f+t*1.4f,"e2cca2");
                if(f.InsulationMm>=160) Box(x,sill*.49f-t*.70f,0,bay,.04f,.30f+t*1.4f,"806d50");
            }
            if(!working||(i+.5f)/bays<=M06Enclosure)M06Eave(f.Roof,x,bay,top+.09f,i);
        }
    }
}
