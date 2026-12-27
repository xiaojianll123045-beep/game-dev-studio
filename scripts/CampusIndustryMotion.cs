using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

internal partial class CampusView
{
    private MultiMesh _steam, _truck;
    private OmniLight3D _beacon;
    private float _freightPhase;
    private int _movingSteamBays;
    private int M08Tier;
    private MultiMesh M08Wheels, M08Carrier;
    private MultiMesh M08Rotors;
    private float M08RotorAngle;

    private void BuildIndustrialMotion(CampusRenderSnapshot s)
    {
        int chimneys = !s.Gallery && s.Fab ? WaferBays(s) : 0;
        _movingSteamBays = chimneys;
        M08Tier = Math.Clamp(s.Plant.WaferTier,0,2);
        _steam = MotionBatch("CoolingSteam", Form.Crown, s.IdleFab ? Math.Min(1, chimneys) : chimneys * 3);
        _truck = MotionBatch("WaferFreight", Form.Bevel, chimneys > 0 ? 13 : 0);
        if (_steam != null) for (int i = 0; i < _steam.InstanceCount; i++) _palette.Paint(_steam, i, new Color(s.IdleFab ? "a6b2ab" : "d9e2d8"));
        M08Rotors = MotionBatch("IntakeRotors", Form.Block, chimneys * 2);
        if (M08Rotors != null) for (int i=0;i<M08Rotors.InstanceCount;i++) _palette.Paint(M08Rotors,i,new Color("a4b4a7"));
        string[] livery = ["ac7050","c4cec1",Iron,Iron,"496d73","cc9764","a57955","c4aa7b","c2a885","8f9e92","aa6d49","d5bf8f","d5bf8f"];
        if (_truck != null) for (int i=0;i<_truck.InstanceCount;i++) _palette.Paint(_truck,i,new Color(livery[i]));
        M08Wheels=MotionBatch("FreightWheels",Form.Column,chimneys>0?4:0);
        M08Carrier=MotionBatch("CarrierAGV",Form.Bevel,chimneys>0&&s.Plant.Packaging>0?6:0);
        if(M08Wheels!=null) for(int i=0;i<4;i++)_palette.Paint(M08Wheels,i,new Color("374646"));
        string[] carrierPaint=[Iron,"c19852","adbcaf","708c87",Iron,"d3aa66"];
        if(M08Carrier!=null) for(int i=0;i<6;i++)_palette.Paint(M08Carrier,i,new Color(carrierPaint[i]));
        _beacon = null;
        if (s.Gallery || !s.Alert) return;
        var lab = s.Furniture.FirstOrDefault(p => p.Kind.StartsWith("Lab/", StringComparison.Ordinal));
        if (lab == null && !s.Chip) return;
        _beacon = new OmniLight3D { Name = "LabWarningLight", OmniRange = 5, LightColor = new Color(s.Plant.RedAlert ? "ef4d34" : "ffc358"),
            Position = lab == null ? new(14.84f,3.97f,-6.13f) : new(lab.X,1.85f,lab.Z) };
        _model.AddChild(_beacon);
    }
    private void AnimateIndustry(float delta)
    {
        if (_beacon != null) _beacon.LightEnergy = .45f + (.5f + .5f * MathF.Cos(_phase * 3.6f)) * 2;
        if (_truck == null) return;
        var s = _snapshot; int bays = _movingSteamBays;
        Vector3 origin=new(-9,0,-6);
        if (!s.IdleFab) M08RotorAngle = Mathf.PosMod(M08RotorAngle + delta*2.8f,Mathf.Tau);
        for(int i=0;i<M08Rotors.InstanceCount;i++) Pose(M08Rotors,i,origin+M08Intake(M08Tier,i/2,(3.4f+bays*.92f)/2),new(.69f,.055f,.125f),M08RotorAngle+i*Mathf.Pi/2);
        for (int i = 0; i < _steam.InstanceCount; i++) {
            float rise = Mathf.PosMod(_phase * (s.IdleFab ? .22f : .40f) + i / 3f, 1);
            float size = (.18f + rise * .66f) * (s.IdleFab ? .37f : 1) * Math.Clamp((1 - rise) * 6, 0, 1);
            Pose(_steam, i, origin+M08Outlet(M08Tier,i/3)+new Vector3(rise*.48f,rise*(s.IdleFab?.57f:1.67f),0), new(size, size * .80f, size));
        }
        if (!s.IdleFab) _freightPhase = Mathf.PosMod(_freightPhase + delta * .33f, Mathf.Tau);
        float x = -9 + 4.23f * MathF.Sin(_freightPhase), direction = MathF.Cos(_freightPhase) >= 0 ? 1 : -1;
        float z = -5 + (3.4f + bays * .92f) / 2-.30f;
        Pose(_truck, 0, new(x + direction * .65f,.18f,z), new(.65f,.63f,.81f));
        Pose(_truck, 1, new(x - direction * .27f,.26f,z), new(1.18f,.80f,.84f));
        // Raked front glazing and a short projecting hood below the windscreen.
        _truck.SetInstanceTransform(4,new Transform3D(new Basis(Vector3.Back,direction*.15f).ScaledLocal(new(.61f,.34f,.84f)),new(x+direction*.66f,.44f,z)));
        Pose(_truck,10,new(x+direction*.95f,.24f,z),new(.37f,.23f,.81f));
        for(int i=0;i<2;i++)Pose(_truck,11+i,new(x+direction*1.14f,.23f,z+(i-.5f)*.54f),new(.04f,.10f,.16f));
        Pose(_truck,5,new(x+direction*.64f,.61f,z),new(.65f,.09f,.86f));
        Pose(_truck,6,new(x-direction*.27f,.13f,z),new(1.2f,.11f,.86f));
        Pose(_truck,7,new(x+direction*.97f,.16f,z),new(.045f,.075f,.71f));
        Pose(_truck,2,new(x,-.01f,z),new(1.78f,.20f,.72f));
        Pose(_truck,3,new(x+direction*.99f,.04f,z),new(.11f,.12f,.86f));
        for(int i=0;i<2;i++)Pose(_truck,8+i,new(x-direction*(.03f+i*.46f),.28f,z),new(.08f,.83f,.87f));
        for(int i=0;i<4;i++) {
            Vector3 axle=new(x+(i%2-.5f)*1.28f,-.045f,z+(i/2-.5f)*.84f);
            M08Wheels.SetInstanceTransform(i,new Transform3D(new Basis(Vector3.Right,Mathf.Pi/2).ScaledLocal(new(.38f,.14f,.38f)),axle));
        }
        if(M08Carrier!=null) {
            Vector3 a=new(-9-3.77f*Mathf.Sin(_freightPhase),-.14f,z+.83f);
            Pose(M08Carrier,0,a,new(.95f,.19f,.47f));
            Pose(M08Carrier,1,a+new Vector3(0,.15f,0),new(1.01f,.16f,.50f));
            Pose(M08Carrier,2,a+new Vector3(-.13f,.38f,0),new(.57f,.35f,.43f));
            Pose(M08Carrier,3,a+new Vector3(-.13f,.58f,0),new(.51f,.09f,.38f));
            Pose(M08Carrier,4,a+new Vector3(.32f,.28f,0),new(.14f,.19f,.21f));
            Pose(M08Carrier,5,a+new Vector3(.32f,.40f,0),new(.12f,.07f,.15f));
        }
    }
}
