using Godot;
using System;
using System.Collections.Generic;

internal partial class CampusView
{
    // Flat-sided horizontal rings. Sections may shift independently (chin, fringe,
    // trouser break, lapel). Adjacent triangles share their quad's face normal.
    private readonly record struct M09Ring(float Y,float Width,float Depth,float X=0,float Z=0);
    private sealed class M09Sculpt
    {
        private readonly SurfaceTool M09Tool=new();
        private readonly CampusView M09Owner;
        internal int M09Weight;
        internal float M09Lift;
        internal M09Sculpt(CampusView owner){M09Owner=owner;M09Tool.Begin(Mesh.PrimitiveType.Triangles);}
        internal void M09Face(Vector3 a,Vector3 b,Vector3 c,Color color)
        {
            Vector3 normal=(b-a).Cross(c-a).Normalized();
            M09Vertex(a,normal,color);
            M09Vertex(c,normal,color);
            M09Vertex(b,normal,color);
        }
        private void M09Vertex(Vector3 v,Vector3 normal,Color color)
        {
            M09Tool.SetUV(new(M09Weight,M09Lift));
            M09Tool.SetNormal(normal);
            M09Tool.SetUV2(new(color.R,color.G));
            M09Tool.AddVertex(v);
        }
        internal void M09Shell(string hex,int sides,params M09Ring[] rings)
        {
            var color=M09Owner.M09Swatch(hex); var previous=new Vector3[sides];
            for(int level=0;level<rings.Length;level++) {
                var r=rings[level];var next=new Vector3[sides];
                float correction=1/MathF.Cos(Mathf.Pi/sides);
                for(int i=0;i<sides;i++) {
                    float theta=(i+.5f)*Mathf.Tau/sides;
                    next[i]=new(r.X+r.Width*.5f*correction*MathF.Cos(theta),r.Y,r.Z+r.Depth*.5f*correction*MathF.Sin(theta));
                }
                for(int i=0;i<sides;i++) {
                    int j=(i+1)%sides;
                    if(level>0){M09Face(previous[i],next[i],next[j],color);M09Face(previous[i],next[j],previous[j],color);}
                    if(level==0)M09Face(new(r.X,r.Y,r.Z),next[i],next[j],color);
                    if(level==rings.Length-1)M09Face(new(r.X,r.Y,r.Z),next[j],next[i],color);
                }
                previous=next;
            }
        }
        internal void M09Tile(string color,float x,float y,float z,float w,float h,float d) =>
            M09Shell(color,4,new(y-h/2,w,d,x,z),new(y+h/2,w,d,x,z));
        internal void M09Oval(string color,float x,float y,float z,float w,float h,float d,int sides=6) =>
            M09Shell(color,sides,new(y-h/2,w*.52f,d*.54f,x,z),new(y+h*.06f,w,d,x,z),new(y+h/2,w*.57f,d*.58f,x,z));
        internal Mesh M09Finish(Material material){M09Tool.Index();var mesh=M09Tool.Commit();mesh.SurfaceSetMaterial(0,material);M09Tool.Dispose();return mesh;}
    }

    private readonly record struct M09Slot(MultiMesh Batch,int Index)
    {
        internal void M09Pose(Vector3 origin,Basis basis) => Batch.SetInstanceTransform(Index,new(basis,origin));
    }
    private sealed record M09Figure(M09Slot Standing,M09Slot Folded,bool HasSeat,M09Slot[] Parts)
    {
        internal int VisiblePose=-1;
        internal float OutsideTime;
        internal bool Select(int pose)
        {
            if(VisiblePose==pose) return false;
            if(pose!=1 && (VisiblePose==1 || VisiblePose<0)) Standing.M09Pose(HiddenActor,Basis.Identity);
            if(HasSeat && pose!=2 && (VisiblePose==2 || VisiblePose<0)) Folded.M09Pose(HiddenActor,Basis.Identity);
            if(pose!=3 && (VisiblePose==3 || VisiblePose<0))
                foreach(var part in Parts) part.M09Pose(HiddenActor,Basis.Identity);
            VisiblePose=pose;
            return true;
        }
    }
    private M09Figure[] M09Figures=[];
    // UV2 contains fixed palette coordinates. (1,1) selects the per-instance fabric dye.
    private const string M09Dye="*";
    private ShaderMaterial M09FigureMaterial;
    private MultiMesh M09SwatchWriter;
    private readonly Dictionary<string,Color> M09Swatches=new();
    private Color M09Swatch(string hex)
    {
        if(hex==M09Dye)return Colors.White;
        if(M09Swatches.TryGetValue(hex,out var uv))return uv;
        _palette.Paint(M09SwatchWriter,0,new Color(hex)); uv=M09SwatchWriter.GetInstanceCustomData(0);
        M09Swatches.Add(hex,uv);return uv;
    }
    private void M09PrepareMaterial()
    {
        if(M09FigureMaterial!=null)return;
        M09SwatchWriter=new MultiMesh {TransformFormat=MultiMesh.TransformFormatEnum.Transform3D,UseColors=true,UseCustomData=true,InstanceCount=1};
        M09FigureMaterial=new ShaderMaterial{Shader=new Shader{Code="""
            shader_type spatial;
            render_mode diffuse_burley,specular_schlick_ggx;
            uniform sampler2D palette:source_color,filter_nearest,repeat_disable;
            varying flat vec2 swatch;
            void vertex(){VERTEX.y+=INSTANCE_CUSTOM.a*UV.y;VERTEX.z-=INSTANCE_CUSTOM.a*UV.y*.23;VERTEX.z+=UV.x*(INSTANCE_CUSTOM.b-.5)*.28*clamp((-.20-VERTEX.y)*2.,0.,1.);swatch=UV2.x>0.995 && UV2.y>0.995 ? INSTANCE_CUSTOM.xy : UV2;}
            void fragment(){ALBEDO=texture(palette,swatch).rgb;ROUGHNESS=.88;}
            """}};
        M09FigureMaterial.SetShaderParameter("palette",_matte.GetShaderParameter("palette"));
    }
    private readonly Dictionary<string,Mesh> M09MeshLibrary=new();
    private sealed class M09Group
    {
        internal int M09Count,M09Cursor; internal MultiMesh M09Batch;
    }
}
