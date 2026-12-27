using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

internal partial class CampusView
{
    private enum Activity { Work, Idle, Lounge, Coffee, CarryBox, Farewell }
    private sealed record Pawn(CampusActor Person, int Seed, Vector3 Anchor, float Angle, Activity Action, string Desk, float Scale = 1) {
        internal bool Seated => Desk != null;
        internal bool Exiting => Action is Activity.CarryBox or Activity.Farewell;
    }
    private Pawn[] _actors = [];
    private Vector3[][] _commutes=[];
    private Journey[] _journeys = [];
    private Vector3[] _actorHeads = [];
    private static readonly Vector3 HiddenActor = new(0,-1000,0);
    private MultiMesh _loads;
    private int[] M09LoadSlots=[];
    private static readonly string[] Coats = ["536f67", "687e9c", "aa705c", "837394", "557e86", "a78c59", "596479", "85956b"];
    private static readonly string[] Skin = ["d2a783", "80553f", "e1b98f", "ae7656", "9e684e"];
    private static readonly string[] Hair = ["59483d", "453e3a", "8b674b", "66504a", "ad8a62"];

    private MultiMesh MotionBatch(string name, Form form, int count)
    {
        if (count == 0) return null;
        var batch = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseColors = true,
            UseCustomData = true, Mesh = _forms[form], InstanceCount = count };
        _model.AddChild(new MultiMeshInstance3D { Name = name, Multimesh = batch });
        return batch;
    }
    private static Vector3 ChairPosition(CampusProp desk)
    {
        var seat=CampusPieces.SeatSurface(desk)*CampusPieces.FurnitureScale(desk);
        // The seated M09 thigh extends .25 below its root.
        return new Vector3(desk.X,.25f,desk.Z)+seat.Rotated(Vector3.Up,Mathf.DegToRad(desk.Angle));
    }
    private static int Appearance(int id) => (int)(unchecked((uint)id * 2654435761u) >> 1);

    private void BuildActors(CampusRenderSnapshot s)
    {
        int budget = s.Gallery ? 0 : GlobalSettings.CampusQuality == 2 ? 300 : 150;
        var desks = s.Furniture.Where(p => p.Kind.StartsWith("Office/", StringComparison.Ordinal)).ToDictionary(p => p.Kind);
        var dedicated = (s.Studios?.Seats ?? []).Where(t => t.Present && t.EmployeeId.HasValue && t.Number is >= 1 and <= 5)
            .DistinctBy(t => t.Socket).ToDictionary(t => t.Socket);
        var floorFrame = StudioFloorPose(s);
        var named = s.Named.DistinctBy(p=>p.Id).OrderBy(p => p.Retiring).Take(budget).ToArray();
        var reserved = named.Where(a => a.Desk != null).Select(a => a.Desk).ToHashSet();
        var spare = new Queue<CampusProp>(desks.Values.Where(p => !reserved.Contains(p.Kind)));

        int exits = Math.Min(Math.Min(12, s.Leaving), budget - named.Length);
        int ordinary = Math.Clamp(s.Staff - named.Count(p => !p.Retiring), 0, budget - named.Length - exits);
        int seniors = (int)Math.Round(ordinary * Math.Clamp(s.SeniorShare, 0, 1));
        _actors = new Pawn[named.Length + ordinary + exits];
        _actorHeads = new Vector3[_actors.Length];
        for (int i = 0; i < _actors.Length; i++) {
            CampusActor person = i < named.Length ? named[i] : null;
            int row = i - named.Length;
            int seed = Appearance(person?.Id ?? (-i - 1));
            Vector3 anchor = HiddenActor;
            if (person?.Desk is {} socket && dedicated.TryGetValue(socket, out var seat) && seat.EmployeeId == person.Id) {
                var module = s.Studios.Modules.First(m => m.ModuleId == seat.ModuleId);
                var c = module.Bounds.GetCenter();
                var pose = floorFrame * StudioModulePose(new(c.X,0,c.Y),module.QuarterTurns);
                var jig = StudioLocalSeat(seat.Number);
                _actors[i] = new(person,seed,pose * jig.Chair,jig.Yaw - module.QuarterTurns * Mathf.Pi / 2,
                    Activity.Work,socket,floorFrame.Basis.X.Length());
                continue;
            }
            CampusProp desk = null;
            if (person?.Desk != null) desks.TryGetValue(person.Desk, out desk);
            Activity action;
            if (person?.Retiring == true) {
                action = Activity.Farewell;
            } else if (row >= ordinary) action = Activity.CarryBox;
            else {
                if (desk == null) spare.TryDequeue(out desk);
                action = s.Rigor >= 2 && s.Night && i % 3 != 2 ? Activity.Coffee :
                    desk != null ? Activity.Work : s.Rigor == 0 && !s.Night && !s.Layoffs ? Activity.Lounge : Activity.Idle;
                if (desk != null) anchor = ChairPosition(desk);
            }
            _actors[i] = new(person, seed, anchor, Mathf.DegToRad(desk?.Angle ?? 0), action, desk?.Kind);
        }
        BindJourneys(s, named.Length + ordinary);
        int count = _actors.Length;
        M09LoadSlots=new int[count];Array.Fill(M09LoadSlots,-1);
        int cargoCount=0;
        for(int i=0;i<count;i++) if(_actors[i].Action is Activity.CarryBox or Activity.Coffee)M09LoadSlots[i]=cargoCount++;
        _loads=MotionBatch("CampusCarriedItems",Form.Bevel,cargoCount);
        M09Tailor(s,named.Length,ordinary,seniors);
    }

    private static void Pose(MultiMesh batch, int i, Vector3 point, Vector3 size, float angle = 0)
    {
        batch.SetInstanceTransform(i, new Transform3D(new Basis(Vector3.Up, angle).ScaledLocal(size), point));
    }
    private void Animate(float dt)
    {
        _phase += dt;
        AnimateIndustry(dt);
        AnimateConstructionCrew();

        for (int i = 0; i < _actors.Length; i++) {
            var a=_actors[i]; var j=_journeys[i]; var figure=M09Figures[i];
            int load=M09LoadSlots[i];
            if(!j.Done) {
                j.Advance(dt,a);
                if(j.Done) _commutes[i]=null;
            }
            if(j.Done && (a.Exiting || a.Anchor==HiddenActor)) {
                _actorHeads[i]=HiddenActor;
                if(figure.Select(0) && load>=0) Pose(_loads,load,HiddenActor,Vector3.One);
                continue;
            }
            bool seated=j.Done && a.Seated;
            if(seated && figure.VisiblePose==2 && load<0) continue;
            var pos=j.Done ? a.Anchor : j.At(j.Travel);
            if(!j.Done && j.Settle>0) pos=pos.Lerp(a.Anchor,j.Sit);
            bool articulated=false;
            if(!j.Done && figure.Parts.Length!=0) {
                // Enter immediately; allow brief excursions past the frustum edge.
                if(_camera.IsPositionInFrustum(pos)) {
                    figure.OutsideTime=0;
                    articulated=true;
                } else if(figure.VisiblePose==3) {
                    figure.OutsideTime+=dt;
                    articulated=figure.OutsideTime<.08f;
                }
            }
            // Advance still counts down the delay. Repose on visibility changes and keep gestures live.
            if(!j.Done && j.Delay>0 && load<0 && (a.Action is Activity.Work or Activity.Idle) &&
                figure.VisiblePose==(articulated ? 3 : 1)) continue;
            float nod=MathF.Sin((_phase+a.Seed%101)*2.1f), wave=(nod+1)*.5f;
            float gesture=a.Action switch {
                Activity.Coffee=>wave*.35f, Activity.Farewell=>wave*.24f+.24f,
                Activity.Lounge=>wave*.12f, _=>0
            };
            float yaw=j.Done ? a.Angle : j.Yaw;
            var facing=new Basis(Vector3.Up,yaw);
            if(a.Scale != 1) facing = facing.ScaledLocal(Vector3.One * a.Scale);
            Vector3 hand;
            if(articulated) {
                figure.Select(3);
                M09WalkPose(i,j,pos,facing,gesture,out hand);
            } else {
                figure.Select(seated ? 2 : 1);
                var slot=seated ? figure.Folded : figure.Standing;
                var basis=facing;
                if(j.Done && !seated) {
                    // Breathe around the soles, never translate the whole figure off the floor.
                    float breath=nod*.005f;
                    basis=basis.ScaledLocal(new Vector3(1,1+breath,1));
                    pos.Y+=breath*.754f;
                }
                slot.M09Pose(pos,basis);
                var uv=M09ActorUV[i]; uv.A=gesture;
                uv.B=j.Done ? .5f : .5f+j.Stride*.5f*MathF.Cos(j.Travel*Mathf.Tau/.92f);
                slot.Batch.SetInstanceCustomData(slot.Index,uv);
                _actorHeads[i]=pos+basis*new Vector3(0,seated?.385f:.505f,0);
                hand=pos+facing*new Vector3(.20f,(seated?-.084f:-.117f)+gesture,(seated?-.246f:.005f)-gesture*.23f);
            }
            if(load<0) continue;
            bool box=a.Action==Activity.CarryBox;
            var cargo=box ? pos+facing*new Vector3(0,.02f,-.30f) : hand+facing*new Vector3(-.025f,.06f,-.065f);
            Pose(_loads,load,cargo,box ? new Vector3(.51f,.35f,.39f) : new Vector3(.13f,.15f,.13f),yaw);
        }
    }
    public override string _GetTooltip(Vector2 atPosition)
    {
        if (IsCameraDragging || !_inspection || Editing || _lod == 0 || _camera == null) return "";
        float best = 16 * 16; string name = "";
        for (int i = 0; i < _actors.Length; i++) {
            if (_actors[i].Person is not { Name.Length: > 0 } person || _actorHeads[i].Y < 0) continue;
            float distance = _camera.UnprojectPosition(_actorHeads[i]).DistanceSquaredTo(atPosition);
            if (distance < best) { best = distance; name = person.Name; }
        }
        return name;
    }

}
