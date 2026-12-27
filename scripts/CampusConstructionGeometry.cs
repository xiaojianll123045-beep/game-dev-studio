using System;
using System.Collections.Generic;
using System.Linq;

// Cadastral rings share a regional, metre-based coordinate system. Positive winding
// makes collinear shared edges distinguishable from coincident occupied interiors.
internal static class CampusBoundary
{
    internal static IEnumerable<(CampusPoint A, CampusPoint B)> Edges(CampusPoint[] p)
    {
        for (int i = 0; i < p.Length; i++) yield return (p[i], p[(i + 1) % p.Length]);
    }
    static double Cross(CampusPoint a, CampusPoint b, CampusPoint c) => (b.X-a.X)*(c.Z-a.Z)-(b.Z-a.Z)*(c.X-a.X);
    static double Dot(CampusPoint a, CampusPoint b, CampusPoint c) => (b.X-a.X)*(c.X-a.X)+(b.Z-a.Z)*(c.Z-a.Z);
    static double Signed(CampusPoint[] p) => Edges(p).Sum(e => Cross(p[0], e.A, e.B)) / 2;
    internal static double Area(CampusPoint[] p) => Math.Abs(Signed(p));
    internal static bool On(CampusPoint a, CampusPoint b, CampusPoint p) => Math.Abs(Cross(a,b,p)) <= 1e-8 && Dot(p,a,b) <= 1e-8;
    internal static bool Rim(CampusPoint[] ring, CampusPoint p) => Edges(ring).Any(e => On(e.A,e.B,p));
    internal static bool Inside(CampusPoint[] ring, CampusPoint p) => !Rim(ring,p) && CampusFootprint.Contains(ring,p);
    static bool Cut(CampusPoint a, CampusPoint b, CampusPoint c, CampusPoint d) => Math.Sign(Cross(a,b,c))*Math.Sign(Cross(a,b,d)) < 0 && Math.Sign(Cross(c,d,a))*Math.Sign(Cross(c,d,b)) < 0;
    internal static CampusPoint Nearest(CampusPoint a, CampusPoint b, CampusPoint p) {
        double t=Math.Clamp(Dot(a,b,p)/Math.Max(1e-12,Dot(a,b,b)),0,1);
        return new(a.X+t*(b.X-a.X),a.Z+t*(b.Z-a.Z));
    }
    internal static double Distance(CampusPoint a, CampusPoint b) => Math.Sqrt(Dot(a,b,b));
    internal static bool WallConflict(CampusPoint a,CampusPoint b,CampusPoint c,CampusPoint d) {
        if(Cut(a,b,c,d)) return true;
        if(Math.Abs(Cross(a,b,c))>1e-8 || Math.Abs(Cross(a,b,d))>1e-8) return false;
        return Math.Min(Dot(a,b,b),Math.Max(Dot(a,b,c),Dot(a,b,d)))-Math.Max(0,Math.Min(Dot(a,b,c),Dot(a,b,d)))>1e-8;
    }
    internal static CampusPoint[] Ring(CampusPoint[] input)
    {
        if (input == null || input.Length < 3 || input.Any(p => !double.IsFinite(p.X) || !double.IsFinite(p.Z))) throw new CampusPlanError("polygon");
        var p = input.ToList();
        if (p[0] == p[^1]) p.RemoveAt(p.Count-1);
        if (p.Distinct().Count() != p.Count) throw new CampusPlanError("polygon");
        for (int i = p.Count-1; i >= 0 && p.Count >= 3; --i) {
            var a=p[(i+p.Count-1)%p.Count]; var b=p[i]; var c=p[(i+1)%p.Count];
            if (Cross(a,b,c)!=0) continue;
            if (!On(a,c,b)) throw new CampusPlanError("polygon");
            p.RemoveAt(i);
        }
        var points = p.ToArray();
        if (points.Length<3 || !(Area(points)>0) || !double.IsFinite(Area(points))) throw new CampusPlanError("polygon");
        for(int i=0;i<points.Length;i++) for(int j=i+2;j<points.Length;j++) {
            if(i==0 && j==points.Length-1) continue;
            var a=points[i]; var b=points[(i+1)%points.Length]; var c=points[j]; var d=points[(j+1)%points.Length];
            if(Cut(a,b,c,d)||On(a,b,c)||On(a,b,d)||On(c,d,a)||On(c,d,b)) throw new CampusPlanError("polygon");
        }
        if (Signed(points)<0) Array.Reverse(points);
        int first=Array.IndexOf(points,points.OrderBy(v=>v.X).ThenBy(v=>v.Z).First());
        return points.Skip(first).Concat(points.Take(first)).ToArray();
    }
    // Split at boundary vertices as well as proper crossings. A chord of a concave
    // lot can leave and re-enter it at reflex vertices without crossing an edge.
    static IEnumerable<CampusPoint> Samples(CampusPoint a, CampusPoint b, CampusPoint[] other)
    {
        var cuts=other.Where(p=>On(a,b,p)).Append(a).Append(b).Distinct().OrderBy(p=>Dot(a,b,p)).ToArray();
        for(int i=1;i<cuts.Length;i++) yield return new((cuts[i-1].X+cuts[i].X)/2,(cuts[i-1].Z+cuts[i].Z)/2);
    }
    internal static bool Covers(CampusPoint[] outer, CampusPoint[] inner) => Edges(inner).All(e =>
        !Edges(outer).Any(t=>Cut(e.A,e.B,t.A,t.B)) && Samples(e.A,e.B,outer).All(p=>Rim(outer,p)||Inside(outer,p)));
    internal static bool Overlap(CampusPoint[] a, CampusPoint[] b) {
        foreach(var e in Edges(a)) foreach(var t in Edges(b)) {
            if(Cut(e.A,e.B,t.A,t.B)) return true;
            if(Cross(e.A,e.B,t.A)!=0 || Cross(e.A,e.B,t.B)!=0) continue;
            double lo=Dot(e.A,e.B,t.A), hi=Dot(e.A,e.B,t.B);
            if(hi>lo && Math.Max(0,lo)<Math.Min(Dot(e.A,e.B,e.B),hi)) return true;
        }
        return Edges(a).Any(e=>Samples(e.A,e.B,b).Any(p=>Inside(b,p))) || Edges(b).Any(e=>Samples(e.A,e.B,a).Any(p=>Inside(a,p)));
    }
    internal static bool Doorway(CampusPoint[] a, CampusPoint[] b, CampusPoint at,double width=.9) {
        int meeting=0;
        foreach(var e in Edges(a).Where(e=>On(e.A,e.B,at)))foreach(var span in CampusFootprint.Shared(e.A,e.B,b)) {
            double atM=Math.Sqrt(Dot(e.A,at,at)),left=atM-span.From,right=span.To-atM;
            if(left>=width/2-1e-7 && right>=width/2-1e-7)return true;
            if((at==e.A||at==e.B)&&Math.Min(left,right)>=-1e-7&&Math.Max(left,right)>=width/2-1e-7)meeting++;
        }
        return meeting>=2;
    }
    internal static CampusPoint[] BridgeDeck(CampusPoint from, CampusPoint to, double width) {
        double dx = to.X - from.X, dz = to.Z - from.Z;
        double length = Math.Sqrt(dx * dx + dz * dz);
        if (length <= 0 || !double.IsFinite(length * width) || width <= 0) throw new CampusPlanError("bridge");
        double nx = -dz / length * width / 2, nz = dx / length * width / 2;
        return [new(from.X+nx, from.Z+nz), new(from.X-nx, from.Z-nz), new(to.X-nx, to.Z-nz), new(to.X+nx, to.Z+nz)];
    }
    internal static CampusPoint[] Box(double x,double z,double w,double d) => [new(x,z),new(x+w,z),new(x+w,z+d),new(x,z+d)];
}
internal sealed class CampusPlanError(string key, string target = "") : Exception(key) { internal string Target { get; } = target; }
