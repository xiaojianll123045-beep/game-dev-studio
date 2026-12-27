using Godot;
using System;
using System.Collections.Generic;

internal partial class CampusView
{
    private enum Form { Block, Column, Bevel, Crown, Lens, Pane, DisplayGlass, Wedge }
    private readonly Dictionary<Form, Mesh> _forms = new();
    private readonly Dictionary<Form, List<(Transform3D Pose, Color Tint)>> _instances = new();
    private Transform3D _frame = Transform3D.Identity;
    private ShaderMaterial _matte;
    // Named meshes owned by one art file. Each key is batched like a Form, so files can add shapes without editing this one.
    private readonly Dictionary<string, (Mesh Mesh, List<(Transform3D Pose, Color Tint)> Parts)> _custom = new();
    private const string Iron = "35494a", Cedar = "975835", Cream = "dfcfac", Glazing = "689c9e", Brass = "cc914b";

    // A profile sweeps several rings around the vertical axis. Each triangular face has its own normal.
    private static ArrayMesh Profile(int sides, params (float Height,float Radius,float Twist)[] rings)
    {
        var surface = new SurfaceTool(); surface.Begin(Mesh.PrimitiveType.Triangles);
        Vector3 Point(int j,int i) {
            var ring=rings[j]; float angle=(i+.5f)*Mathf.Tau/sides+ring.Twist;
            float radius=ring.Radius/(sides==4?Mathf.Cos(Mathf.Pi/4):1);
            return new(Mathf.Cos(angle)*radius,ring.Height,Mathf.Sin(angle)*radius);
        }
        void Face(Vector3 a,Vector3 b,Vector3 c) {
            var normal=(b-a).Cross(c-a); if(normal.LengthSquared()<.0000001f)return;
            normal=normal.Normalized(); var center=(a+b+c)/3;
            if(normal.Dot(center)<0){ (b,c)=(c,b); normal=-normal; }
            foreach(var p in new[]{a,c,b}){surface.SetNormal(normal);surface.AddVertex(p);}
        }
        for(int i=0;i<sides;i++) {
            int n=(i+1)%sides;
            for(int j=0;j<rings.Length-1;j++) {
                Face(Point(j,i),Point(j,n),Point(j+1,n));Face(Point(j,i),Point(j+1,n),Point(j+1,i));
            }
            Face(new(0,rings[0].Height,0),Point(0,i),Point(0,n));
            int top=rings.Length-1;Face(new(0,rings[top].Height,0),Point(top,i),Point(top,n));
        }
        return surface.Commit();
    }
    private void SetupForms()
    {
        var matte=_palette.Material(.89f); _matte=matte;
        _forms[Form.Wedge]=Wedge();
        _box=new BoxMesh(); _forms[Form.Block]=_box;
        _forms[Form.Bevel]=Profile(4,(-.5f,.445f,0),(-.37f,.5f,0),(.36f,.5f,0),(.5f,.445f,0));
        _forms[Form.Column]=new CylinderMesh { TopRadius=.5f,BottomRadius=.5f,Height=1,RadialSegments=12,Rings=0 };
        _forms[Form.Crown]=Profile(7,(-.5f,.13f,0),(-.28f,.43f,.20f),(.06f,.5f,0),(.34f,.39f,.22f),(.5f,.10f,0));
        _forms[Form.Lens]=Profile(16,(-.5f,.34f,0),(-.24f,.48f,0),(.25f,.5f,0),(.5f,.38f,0));
        _forms[Form.Pane]=new BoxMesh();
        foreach(var (form,mesh) in _forms){ mesh.SurfaceSetMaterial(0,form==Form.Pane?_glass:matte); _instances[form]=new(); }
        _forms[Form.DisplayGlass] = new BoxMesh { Material = _palette.DisplayGlass() };
        _instances[Form.DisplayGlass] = new();
    }
    // Unit triangular prism: base at y=-.5 spanning x and z, ridge at y=.5 along x. Scale it for gable roofs and ramps.
    private static ArrayMesh Wedge()
    {
        var surface = new SurfaceTool(); surface.Begin(Mesh.PrimitiveType.Triangles);
        Vector3 a=new(-.5f,-.5f,-.5f),b=new(.5f,-.5f,-.5f),c=new(.5f,-.5f,.5f),d=new(-.5f,-.5f,.5f),e=new(-.5f,.5f,0),f=new(.5f,.5f,0);
        void Face(params Vector3[] p){var n=(p[1]-p[0]).Cross(p[2]-p[0]).Normalized();if(n.Dot((p[0]+p[1]+p[2])/3)<0){System.Array.Reverse(p);n=-n;}
            for(int i=1;i+1<p.Length;i++)foreach(var q in new[]{p[0],p[i+1],p[i]}){surface.SetNormal(n);surface.AddVertex(q);}}
        Face(a,b,c,d);Face(a,b,f,e);Face(d,c,f,e);Face(a,d,e);Face(b,c,f);
        return surface.Commit();
    }
    // Places an instance of a named mesh. build runs once per view; the mesh gets the shared matte material unless it has its own.
    private void Custom(string key,System.Func<Mesh> build,float x,float y,float z,float w,float h,float d,string tint,float yaw=0,float pitch=0,float roll=0)
    {
        if(!_custom.TryGetValue(key,out var slot)){var mesh=build();if(mesh.SurfaceGetMaterial(0)==null)mesh.SurfaceSetMaterial(0,_matte);slot=(mesh,new());_custom[key]=slot;}
        var rotation=Basis.FromEuler(new(Mathf.DegToRad(pitch),Mathf.DegToRad(yaw),Mathf.DegToRad(roll)));
        slot.Parts.Add((_frame*new Transform3D(rotation.ScaledLocal(new(w,h,d)),new(x,y,z)),new Color(tint)));
    }
    private void Piece(Form form,float x,float y,float z,float w,float h,float d,string tint,float yaw=0,float pitch=0,float roll=0)
    {
        var rotation=Basis.FromEuler(new(Mathf.DegToRad(pitch),Mathf.DegToRad(yaw),Mathf.DegToRad(roll)));
        var pose=new Transform3D(rotation.ScaledLocal(new(w,h,d)),new(x,y,z));
        _instances[form].Add((_frame*pose,new Color(tint)));
    }
    private void Box(float x,float y,float z,float w,float h,float d,string tint,float yaw=0) => Piece(Form.Block,x,y,z,w,h,d,tint,yaw);
    private void Bevel(float x,float y,float z,float w,float h,float d,string tint) => Piece(Form.Bevel,x,y,z,w,h,d,tint);
    private void Disc(float x,float y,float z,float w,float h,float d,string tint) => Piece(Form.Column,x,y,z,w,h,d,tint);
    private Transform3D At(float x,float y,float z,float yaw=0,float scale=1) => new(new Basis(Vector3.Up,Mathf.DegToRad(yaw)).ScaledLocal(Vector3.One*scale),new(x,y,z));
    private void Beam(Vector3 a,Vector3 b,float width,float depth,string tint)
    {
        Vector3 axis=(b-a).Normalized(); var side=(Mathf.Abs(axis.Z)>.98f?Vector3.Right:Vector3.Back).Cross(axis).Normalized();
        var basis=new Basis(side,axis,side.Cross(axis)).ScaledLocal(new(width,a.DistanceTo(b),depth));
        _instances[Form.Block].Add((_frame*new Transform3D(basis,(a+b)*.5f),new Color(tint)));
    }
    private void MakeBatches()
    {
        foreach(var (form,parts) in _instances){
            if(parts.Count==0)continue;
            var batch=new MultiMesh {TransformFormat=MultiMesh.TransformFormatEnum.Transform3D, UseColors=true, UseCustomData=true, Mesh=_forms[form],InstanceCount=parts.Count};
            for(int i=0;i<parts.Count;i++){batch.SetInstanceTransform(i,parts[i].Pose);_palette.Paint(batch,i,parts[i].Tint);}
            _model.AddChild(new MultiMeshInstance3D {Multimesh=batch});
        }
        foreach(var (key,slot) in _custom){
            if(slot.Parts.Count==0)continue;
            var batch=new MultiMesh {TransformFormat=MultiMesh.TransformFormatEnum.Transform3D, UseColors=true, UseCustomData=true, Mesh=slot.Mesh,InstanceCount=slot.Parts.Count};
            for(int i=0;i<slot.Parts.Count;i++){batch.SetInstanceTransform(i,slot.Parts[i].Pose);_palette.Paint(batch,i,slot.Parts[i].Tint);}
            _model.AddChild(new MultiMeshInstance3D {Multimesh=batch,Name=key});
            slot.Parts.Clear();
        }
        _palette.Upload();
    }
    private void Hit(float x,float y,float z,float w,float h,float d,string id) => _links.Add((new Aabb(new Vector3(x-w/2,y-h/2,z-d/2),new(w,h,d)),id));

    private void RoofFan(float x,float y,float z,float diameter)
    {
        Bevel(x,y+.16f,z,diameter*1.2f,.34f,diameter*1.2f,"a3b0a7");Disc(x,y+.37f,z,diameter,.09f,diameter,Iron);
        for(int i=0;i<4;i++) Box(x,y+.427f,z,diameter*.83f,.045f,.075f,"9ca8a3",i*45);
        Disc(x,y+.46f,z,.20f,.09f,.20f,"657974");
    }
}
