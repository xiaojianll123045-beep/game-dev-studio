using System;
using System.Linq;
using System.Collections.Generic;

public readonly record struct CampusPoint(double X,double Z);
public readonly record struct CampusCorridor(int X,int Z,int Width,int Depth)
{
    [System.Text.Json.Serialization.JsonIgnore] public CampusRoom Shape => new(CampusUse.Office,X,Z,Width,Depth,-1);
    internal bool Fits(CampusRules r) => Width>=1 && Depth>=1 && (Width==1 || Depth==1) && Width<=r.FloorWidth && Depth<=r.RoomDepth &&
        X>=0 && X<=r.FloorWidth-Width && Z>=0 && Z<=r.FloorDepth-Depth && (Z+Depth<=r.RoomDepth || Z>=r.FloorDepth-r.RoomDepth);
}
public static class CampusFootprint
{
    internal static CampusRules WithRoomBands(CampusRules rules, int corridorStart, int corridorEnd)
    {
        if (corridorStart < 2 || corridorEnd > rules.FloorDepth - 2 || (long)corridorEnd - corridorStart < 2)
            throw new System.Text.Json.JsonException("Invalid legacy campus corridor");
        int depth = Math.Min(corridorStart, rules.FloorDepth - corridorEnd);
        return depth == rules.RoomDepth ? rules : rules with { RoomDepth = depth };
    }

    public static double Area(CampusPoint[] points)
    {
        double twice=0;
        for(int i=0;i<points.Length;i++){var a=points[i];var b=points[(i+1)%points.Length];twice+=a.X*b.Z-b.X*a.Z;}
        return Math.Abs(twice)/2;
    }
    private static double Cross(CampusPoint a,CampusPoint b,CampusPoint p)=>(b.X-a.X)*(p.Z-a.Z)-(b.Z-a.Z)*(p.X-a.X);
    private static bool Cuts(CampusPoint a,CampusPoint b,CampusPoint c,CampusPoint d)=>Cross(a,b,c)*Cross(a,b,d)<0 && Cross(c,d,a)*Cross(c,d,b)<0;
    private static bool OnEdge(CampusPoint a,CampusPoint b,CampusPoint p)=>Math.Abs(Cross(a,b,p))<1e-7 && p.X>=Math.Min(a.X,b.X)-1e-7 && p.X<=Math.Max(a.X,b.X)+1e-7 && p.Z>=Math.Min(a.Z,b.Z)-1e-7 && p.Z<=Math.Max(a.Z,b.Z)+1e-7;
    public static bool Contains(CampusPoint[] v,CampusPoint p)
    {
        bool inside=false;
        for(int i=0,j=v.Length-1;i<v.Length;j=i++) {
            var a=v[i];var b=v[j];if(OnEdge(a,b,p))return false;
            if((a.Z>p.Z)!=(b.Z>p.Z) && p.X<(b.X-a.X)*(p.Z-a.Z)/(b.Z-a.Z)+a.X)inside=!inside;
        }
        return inside;
    }
    public static bool Valid(CampusRoom room, CampusRules rules)
    {
        var v=room.Outline;if(v==null)return true;
        if(v.Length<3||v.Length>64||v.Any(p=>!double.IsFinite(p.X)||!double.IsFinite(p.Z)||p.X<room.X||p.X>room.X+room.Width||p.Z<room.Z||p.Z>room.Z+room.Depth)||v.Distinct().Count()!=v.Length||Area(v)<2)return false;
        for(int i=0;i<v.Length;i++){
            var a=v[i];var b=v[(i+1)%v.Length];
            for(int j=i+2;j<v.Length;j++){
                if(i==0&&j==v.Length-1)continue;
                var c=v[j];var d=v[(j+1)%v.Length];if(Cuts(a,b,c,d)||OnEdge(a,b,c)||OnEdge(a,b,d)||OnEdge(c,d,a)||OnEdge(c,d,b))return false;
            }
        }
        return true;
    }
    public static CampusPoint[] Boundary(CampusRoom r)=>r.Outline??[new(r.X,r.Z),new(r.X+r.Width,r.Z),new(r.X+r.Width,r.Z+r.Depth),new(r.X,r.Z+r.Depth)];
    // A point contact never forms a doorway. Both faces use the midpoint of the same shared span.
    internal static IEnumerable<(double From,double To)> Shared(CampusPoint a,CampusPoint b,CampusPoint[] other)
    {
        double dx=b.X-a.X,dz=b.Z-a.Z,length=Math.Sqrt(dx*dx+dz*dz);
        if(length<1-1e-7)yield break;
        dx/=length; dz/=length;
        for(int i=0;i<other.Length;i++){
            var c=other[i];var d=other[(i+1)%other.Length];
            if(Math.Abs(dx*(c.Z-a.Z)-dz*(c.X-a.X))>1e-6 || Math.Abs(dx*(d.Z-a.Z)-dz*(d.X-a.X))>1e-6)continue;
            double u=dx*(c.X-a.X)+dz*(c.Z-a.Z),v=dx*(d.X-a.X)+dz*(d.Z-a.Z);
            double from=Math.Max(0,Math.Min(u,v)),to=Math.Min(length,Math.Max(u,v));
            if(to-from>=1-1e-7)yield return(from,to);
        }
    }
    internal static bool Accessible(CampusRules r,int floorId,IEnumerable<CampusRoom> rooms,IReadOnlyList<CampusCorridor> corridors)
    {
        if(corridors==null || corridors.Count>r.FloorWidth*r.FloorDepth || corridors.Any(c=>!c.Fits(r)))return false;
        var spaces=rooms.Concat(corridors.Select(c=>c.Shape)).ToArray();
        if(spaces.Any(s=>floorId==1 && s.X<6 && s.Z<r.RoomDepth))return false;
        for(int i=0;i<spaces.Length;i++)for(int j=0;j<i;j++)if(Overlap(spaces[i],spaces[j]))return false;
        var outlines=spaces.Select(Boundary).ToList();
        outlines.Add(Boundary(new(CampusUse.Office,0,r.RoomDepth,r.FloorWidth,r.FloorDepth-2*r.RoomDepth,0)));
        var reached=new HashSet<int>{spaces.Length};var queue=new Queue<int>();queue.Enqueue(spaces.Length);
        while(queue.TryDequeue(out int from))for(int i=0;i<spaces.Length;i++){
            if(reached.Contains(i))continue;
            var face=outlines[i];
            if(!Enumerable.Range(0,face.Length).Any(k=>Shared(face[k],face[(k+1)%face.Length],outlines[from]).Any()))continue;
            reached.Add(i);queue.Enqueue(i);
        }
        return reached.Count==outlines.Count;
    }
    internal static HashSet<int> ReachableByDoors(CampusRoom[] rooms, CampusRoom corridor, IReadOnlyList<CampusPoint> doors)
    {
        var outlines = rooms.Append(corridor).Select(Boundary).ToArray();
        var visited = new HashSet<int> { rooms.Length };
        var pending = new Queue<int>();
        pending.Enqueue(rooms.Length);
        while (pending.TryDequeue(out int source))
        {
            for (int target = 0; target < rooms.Length; target++)
            {
                if (visited.Contains(target) || !doors.Any(at => CampusBoundary.Doorway(outlines[source], outlines[target], at))) continue;
                visited.Add(target);
                pending.Enqueue(target);
            }
        }
        return visited;
    }

    public static bool Overlap(CampusRoom a,CampusRoom b)
    {
        if(a.X>=b.X+b.Width||b.X>=a.X+a.Width||a.Z>=b.Z+b.Depth||b.Z>=a.Z+a.Depth)return false;
        if(a.Outline==null && b.Outline==null)return true;
        var av=Boundary(a);var bv=Boundary(b);
        for(int i=0;i<av.Length;i++){
            var p=av[i];var q=av[(i+1)%av.Length];
            if(Contains(bv,p)||Contains(bv,new((p.X+q.X)/2,(p.Z+q.Z)/2)))return true;
            for(int j=0;j<bv.Length;j++){var s=bv[j];var t=bv[(j+1)%bv.Length];if(Cuts(p,q,s,t))return true;
                if(i==0 && (Contains(av,s)||Contains(av,new((s.X+t.X)/2,(s.Z+t.Z)/2))))return true;}
            // Coincident boundaries still enclose overlapping interiors.
            var mid=new CampusPoint((p.X+q.X)/2,(p.Z+q.Z)/2);double dx=(q.Z-p.Z)*1e-5,dz=(p.X-q.X)*1e-5;
            foreach(int sign in new[]{-1,1}) {var inner=new CampusPoint(mid.X+sign*dx,mid.Z+sign*dz);if(Contains(av,inner)&&Contains(bv,inner))return true;}
        }
        return false;
    }
}
