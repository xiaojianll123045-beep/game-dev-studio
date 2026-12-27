using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

internal partial class CampusView
{
    // Cross-sections perpendicular to the wheelbase: belt line, windshield,
    // roof and boot can each occupy a different length on the same chassis.
    private static Mesh M09Coachwork(params (float x,float half,float y,float baseY)[] stations)
    {
        var st=new SurfaceTool();st.Begin(Mesh.PrimitiveType.Triangles);
        void Face(Vector3 a,Vector3 b,Vector3 c){var n=(b-a).Cross(c-a).Normalized();foreach(var v in new[]{a,c,b}){st.SetNormal(n);st.AddVertex(v);}}
        Vector3[] last=null;
        foreach(var (x,half,y,bottom) in stations){
            Vector3[] ring=[new(x,bottom,-half*.96f),new(x,y-.035f,-half),new(x,y,-half*.88f),new(x,y,half*.88f),new(x,y-.035f,half),new(x,bottom,half*.96f)];
            if(last!=null)for(int j=0;j<6;j++){int k=(j+1)%6;Face(last[j],ring[k],ring[j]);Face(last[j],last[k],ring[k]);}
            if(last==null || x==stations[^1].x)for(int j=1;j<5;j++){if(last==null)Face(ring[0],ring[j+1],ring[j]);else Face(ring[0],ring[j],ring[j+1]);}
            last=ring;
        }
        st.Index();var mesh=st.Commit();st.Dispose();return mesh;
    }
    private Node3D _ordinaryParkingBay;
    private readonly List<(Mesh Mesh, (Transform3D Pose,Color Tint)[] Parts)> _ordinaryParkingMeshes = new();
    private static Vector3 M09ParkingSpot(int bay) => new(-11.9f,-.31f,4.9f+bay*2.29f);
    private static bool M09HasFrontageParking(CampusRenderSnapshot s) => !s.Heritage && !s.Fab && s.Plant.Packaging == 0;

    internal void UpdateModParking()
    {
        if (GodotObject.IsInstanceValid(_ordinaryParkingBay) && !_ordinaryParkingBay.IsQueuedForDeletion())
            _ordinaryParkingBay.Visible = !(_visualHost?.Occupied("campus_driveway") ?? false);
    }

    private void BuildOrdinaryParkingBay()
    {
        if (_ordinaryParkingMeshes.Count == 0) return;
        _ordinaryParkingBay = new Node3D { Name = "OrdinaryFrontageParkingBay" };
        foreach (var (mesh,parts) in _ordinaryParkingMeshes)
        {
            var batch = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
                UseColors = true, UseCustomData = true, Mesh = mesh, InstanceCount = parts.Length };
            for (int i=0;i<parts.Length;i++)
            {
                batch.SetInstanceTransform(i,parts[i].Pose);
                _palette.Paint(batch,i,parts[i].Tint);
            }
            _ordinaryParkingBay.AddChild(new MultiMeshInstance3D { Multimesh = batch });
        }
        _ordinaryParkingMeshes.Clear();
        _model.AddChild(_ordinaryParkingBay);
        UpdateModParking();
    }

    private void M09ParkedCar(int year,int bay)
    {
        // Bay zero is independently hideable. Keep the other three ordinary cars, parking
        // lines and wheel stops in their original scenery batches on preference changes.
        var forms = bay == 0 ? _instances.ToDictionary(p=>p.Key,p=>p.Value.Count) : null;
        var custom = bay == 0 ? _custom.ToDictionary(p=>p.Key,p=>p.Value.Parts.Count) : null;
        int era=year<1985?0:year<2007?1:2;
        var spot = M09ParkingSpot(bay);
        var old=_frame; _frame*=At(spot.X,spot.Y,spot.Z,bay%2==0?0:180);
        string paint=(era,bay) switch {(0,0)=>"a86342",(0,1)=>"8a985f",(0,2)=>"c7ab78",(1,0)=>"406965",(1,1)=>"984e4a",(1,2)=>"667489",(2,0)=>"c0cecb",(2,1)=>"527d87",(2,2)=>"a58a58",_=>"716b76"};
        float length=era==0?4.12f:era==1?3.42f:3.87f,half=length/2;
        Custom($"m09.auto.hull.{era}",()=>M09Coachwork((-half,.65f,.55f,.24f),(-half+.19f,.78f,.67f,.22f),(-half*.54f,.80f,.74f,.20f),(half*.48f,.80f,.72f,.20f),(half-.16f,.78f,era==0?.65f:.55f,.22f),(half,.66f,.49f,.26f)),0,0,0,1,1,1,paint);
        float rear=era==0?-1.07f:era==1?-1.4f:-1.48f, front=era==0?.67f:1.12f;
        if(era==2) {
            Custom("m09.auto.fastback",()=>M09Coachwork((-1.63f,.65f,.80f,.65f),(-1.21f,.64f,.98f,.67f),(-.54f,.61f,1.23f,.69f),(.04f,.60f,1.27f,.69f),(.57f,.615f,1.16f,.69f),(1.2f,.69f,.74f,.64f)),0,0,0,1,1,1,"506b70");
            Piece(Form.Bevel,-.21f,1.26f,0,.63f,.045f,1.13f,"485c60",0,0,3);
        } else Custom($"m09.auto.greenhouse.{era}",()=>M09Coachwork((rear,.67f,.76f,.65f),(rear+(era==1?.17f:.50f),.61f,era==1?1.36f:1.25f,.69f),(front-.50f,.58f,era==1?1.34f:1.23f,.69f),(front,.69f,.78f,.66f)),0,0,0,1,1,1,"435959");
        float roofCenter=(rear+front)/2;if(era<2)Bevel(roofCenter,era==1?1.365f:1.26f,0,front-rear-(era==1?.60f:.94f),.085f,1.21f,era==0?"dfcc9f":paint);
        foreach(int side in new[]{-1,1}){
            float z=side*.78f;
            Beam(new(roofCenter,.72f,z*.91f),new(roofCenter-.09f,1.26f,z*.78f),.069f,.06f,era==0?"c6bc9f":paint);
            Box(0,.55f,z,length*.86f,.046f,.05f,era==0?"cebea1":era==1?"465155":paint);
            if(_lod==2){Box(.11f,.65f,z,.14f,.031f,.038f,"ccc4ad");Bevel(front-.27f,.86f,z*1.05f,.16f,.11f,.14f,paint);}
            foreach(int axle in new[]{-1,1}){
                float x=axle*length*.304f;
                Piece(Form.Column,x,.285f,z,.54f,.17f,.54f,"393c3b",0,90);
                Piece(Form.Column,x,.285f,z+side*.094f,.29f,.025f,.29f,era==0?"c1bca8":"919d99",0,90);
            }
            Bevel(half-.025f,.49f,side*.49f,.072f,.105f,era==2?.42f:.27f,"f3df9e");
            Bevel(-half+.016f,.50f,side*.50f,.083f,.119f,.277f,"a94e39");
        }
        if(era<2) {Bevel(half,.34f,0,.12f,.10f,1.46f,era==0?"c5bca7":"495455");Box(half,.48f,0,.055f,.106f,.52f,"495050");}
        else Bevel(half,.52f,0,.078f,.041f,1.17f,"d9d6bd");
        if(era==2 && bay==0){
            Bevel(-1.98f,.38f,-.81f,.24f,.76f,.19f,"e5d7b7");Bevel(-1.98f,.64f,-.81f,.26f,.25f,.21f,"486b64");
            Beam(new(-1.98f,.56f,-.85f),new(-1.93f,.19f,-.78f),.041f,.041f,Iron);
            Beam(new(-1.93f,.19f,-.78f),new(-1.45f,.51f,-.76f),.041f,.041f,Iron);
        }
        _frame=old;
        if (bay != 0) return;
        void Extract(Mesh mesh, List<(Transform3D Pose,Color Tint)> parts, int start)
        {
            int count = parts.Count-start;
            if (count <= 0) return;
            _ordinaryParkingMeshes.Add((mesh,parts.GetRange(start,count).ToArray()));
            parts.RemoveRange(start,count);
        }
        foreach (var (form,parts) in _instances) Extract(_forms[form],parts,forms[form]);
        foreach (var (id,slot) in _custom) Extract(slot.Mesh,slot.Parts,custom.GetValueOrDefault(id));
    }
}
