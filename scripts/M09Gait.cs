using Godot;
using System;

internal partial class CampusView
{
    // Only immutable route data and animation clocks live here. No viewport or mesh references.
    private static float M09Ramp(float start,float end,float t)
    {
        float x=Math.Clamp((t-start)/(end-start),0,1);
        return x*x*(3-2*x);
    }
    private sealed class Journey
    {
        internal readonly Vector3[] Points;
        private readonly float[] distances;
        internal readonly Vector3 Stand;
        internal bool Done;
        internal float Yaw, Travel, Settle, Delay;
        internal float Length => distances[^1];
        internal float Sit => M09Ramp(.26f,.68f,Settle);
        internal float Stride => M09Ramp(0,.20f,Travel)*(1-M09Ramp(0,.23f,Settle));
        internal Journey(Pawn actor,Vector3[] path,float delay)
        {
            Stand=actor.Anchor; Yaw=actor.Angle; Delay=delay;
            Points=path ?? [];
            distances=new float[Points.Length];
            for(int n=1;n<Points.Length;n++) distances[n]=distances[n-1]+Points[n].DistanceTo(Points[n-1]);
            Done=Points.Length<2 || Length<.001f;
            if(!Done) Yaw=Heading(0);
        }
        internal Vector3 At(float distance)
        {
            if(distance<=0) return Points[0];
            if(distance>=Length) return Points[^1];
            int n=Array.BinarySearch(distances,distance);
            if(n>=0) return Points[n];
            n=~n;
            return Points[n-1].Lerp(Points[n],(distance-distances[n-1])/(distances[n]-distances[n-1]));
        }
        internal float Heading(float d)
        {
            var v=At(d+.12f)-At(d-.12f);
            return v.X*v.X+v.Z*v.Z<.000001f ? Yaw : Mathf.Atan2(-v.X,-v.Z);
        }
        internal void Advance(float dt,Pawn actor)
        {
            if(Done || dt<=0) return;
            float wait=Math.Min(dt,Delay); Delay-=wait; dt-=wait;
            if(dt<=0) return;
            if(Travel<Length) {
                float speed=actor.Exiting ? 1.4f : Math.Min(1.42f,MathF.Sqrt(5.6f*(Length-Travel))+.08f);
                Travel=Math.Min(Length,Travel+speed*dt);
                Yaw=Mathf.LerpAngle(Yaw,Heading(Travel),1-MathF.Exp(-13*dt));
                if(actor.Exiting && Travel>=Length) Done=true;
                return;
            }
            Settle+=dt;
            Yaw=Mathf.LerpAngle(Yaw,actor.Angle,Math.Min(1,dt/Math.Max(dt,.26f-Settle+dt)));
            if(Settle>=.68f) Done=true;
        }
    }

    // One step is .46 world units. Both contact endpoints are absolute arc lengths,
    // so a planted sole stays put even on a bend or after a viewport rebuild.
    private static Vector3 M09Foot(Journey j,int side,Basis facing,Vector3 rest,out float pitch,out float heading)
    {
        const float step=.46f;
        float t=j.Travel/step+(side>0 ? 1 : 0);
        float u=t-2*MathF.Floor(t*.5f);
        float last=j.Travel-u*step;
        // Start in a static, staggered stance with the lead foot planted.
        float a=Math.Clamp(last+step*.5f,0,j.Length);
        float b=Math.Min(j.Length,last+step*2.5f);
        float swing=Math.Clamp(u-1,0,1), blend=swing*swing*(3-2*swing);
        float lift=MathF.Sin(swing*Mathf.Pi);
        float y0=j.Heading(a), y1=j.Heading(b);
        Vector3 lateral=Vector3.Right*(side*.098f);
        Vector3 from=j.At(a)+new Basis(Vector3.Up,y0)*lateral;
        Vector3 to=j.At(b)+new Basis(Vector3.Up,y1)*lateral;
        var foot=from.Lerp(to,blend)+Vector3.Up*(lift*.082f);
        float gather=M09Ramp(0,.26f,j.Settle);
        pitch=-.24f*lift*(1-gather);
        heading=Mathf.LerpAngle(Mathf.LerpAngle(y0,y1,blend),j.Yaw,gather);
        return foot.Lerp(rest+facing*lateral,gather)-Vector3.Up*.654f;
    }

    private static void M09Bone(M09Slot slot,Vector3 start,Vector3 end,Basis facing)
    {
        var axis=start-end;
        var y=axis.Normalized();
        var z=facing.X.Cross(y).Normalized();
        slot.M09Pose(start,new Basis(y.Cross(z),axis/.26f,z));
    }

    private static void M09Leg(M09Slot[] parts,int index,Vector3 hip,Vector3 ankle,Basis facing,float pitch,float heading)
    {
        // Equal-length two-link IK. The knee bends toward local -Z, not world -Z.
        var axis=ankle-hip;
        var normal=axis.Normalized();
        var pole=-facing.Z;
        var bend=(pole-normal*normal.Dot(pole)).Normalized();
        float reach=MathF.Sqrt(Math.Max(0,.26f*.26f-axis.LengthSquared()*.25f));
        var knee=(hip+ankle)*.5f+bend*reach;
        M09Bone(parts[index],hip,knee,facing);
        M09Bone(parts[index+1],knee,ankle,facing);
        parts[index+2].M09Pose(ankle,new Basis(Vector3.Up,heading)*new Basis(Vector3.Right,pitch));
    }

    private void M09WalkPose(int i,Journey j,Vector3 root,Basis facing,float gesture,out Vector3 hand)
    {
        var a=_actors[i]; var parts=M09Figures[i].Parts;
        float phase=j.Travel*Mathf.Tau/.92f;
        float amplitude=j.Stride, swing=MathF.Cos(phase)*amplitude, sit=j.Sit;
        float bob=-.023f*MathF.Cos(phase*2)*amplitude;
        var body=root+Vector3.Up*(bob-.12f*sit); // matches folded neck and eye height
        var torso=facing*new Basis(Vector3.Up,.085f*swing)*new Basis(Vector3.Right,-.066f*amplitude-.16f*MathF.Sin(sit*Mathf.Pi));
        parts[0].M09Pose(body,torso);
        _actorHeads[i]=body+torso*new Vector3(0,.505f,0);
        hand=body;
        for(int side=-1;side<=1;side+=2) {
            var shoulder=body+torso*new Vector3(side*.20f,.28f,0);
            float angle=side*.40f*swing+.53f*sit;
            if(a.Action==Activity.CarryBox) angle=.86f;
            else if(side>0 && a.Action is Activity.Coffee or Activity.Farewell)
                angle=a.Action==Activity.Coffee ? .32f+gesture*2.2f+.35f*sit : 1.72f+gesture*1.85f;
            var arm=torso*new Basis(Vector3.Right,angle);
            if(sit>0) {
                // Shorten the projected reach as the elbows fold onto the worktop.
                float target=side>0 && a.Action==Activity.Coffee ? .77f+gesture*2.2f : .77f;
                arm=torso*new Basis(Vector3.Right,Mathf.Lerp(angle,target,sit))
                    .ScaledLocal(new Vector3(1,1-.18f*sit,1));
            }
            parts[side<0?1:2].M09Pose(shoulder,arm);
            if(side>0) hand=shoulder+arm*new Vector3(0,-.395f,-.04f);
            var foot=M09Foot(j,side,facing,j.Points[^1],out float pitch,out float heading);
            foot=foot.Lerp(a.Anchor+facing*new Vector3(side*.098f,-.45f,-.246f),sit);
            var hip=root+facing*new Vector3(side*.098f,-.165f+bob,0);
            M09Leg(parts,side<0?3:6,hip,foot,facing,pitch,heading);
        }
    }
}
