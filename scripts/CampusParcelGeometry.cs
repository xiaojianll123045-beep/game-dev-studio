using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

internal static class CampusParcelGeometry
{
    // Exact areas for containment. Use local coordinates for partial clipping so map offsets
    // do not reduce the precision of the outline passed to Geometry2D.
    internal static double SharedArea(CampusPoint[] first, CampusPoint[] second, double firstArea, double secondArea)
    {
        if (firstArea >= secondArea && CampusBoundary.Covers(first, second)) return secondArea;
        if (secondArea >= firstArea && CampusBoundary.Covers(second, first)) return firstArea;
        var origin = first[0];
        Vector2[] Local(CampusPoint[] ring) => ring.Select(p => new Vector2((float)(p.X - origin.X), (float)(p.Z - origin.Z))).ToArray();
        double area = 0;
        foreach (var path in Geometry2D.IntersectPolygons(Local(first), Local(second))) {
            var ring = path.Select(p => new CampusPoint(p.X, p.Y)).ToArray();
            // The clipper returns any holes with reversed winding.
            area += Geometry2D.IsPolygonClockwise(path) ? -CampusBoundary.Area(ring) : CampusBoundary.Area(ring);
        }
        return Math.Clamp(area, 0, Math.Min(firstArea, secondArea));
    }

    internal static CampusPoint[] Join(CampusPoint[] left, CampusPoint[] right)
    {
        var points=left.Concat(right).Distinct().ToArray();
        var rim=new HashSet<(CampusPoint From,CampusPoint To)>();
        bool shared=false;
        foreach(var (from,to) in CampusBoundary.Edges(left).Concat(CampusBoundary.Edges(right))) {
            var nodes=points.Where(p=>CampusBoundary.On(from,to,p))
                .OrderBy(p=>(p.X-from.X)*(to.X-from.X)+(p.Z-from.Z)*(to.Z-from.Z)).ToArray();
            for(int i=1;i<nodes.Length;i++) {
                if(rim.Remove((nodes[i],nodes[i-1]))) shared=true;
                else if(!rim.Add((nodes[i-1],nodes[i]))) throw new CampusPlanError("boundary");
            }
        }
        if(!shared || rim.Count<3 || rim.GroupBy(e=>e.From).Any(g=>g.Count()!=1)) throw new CampusPlanError("boundary");
        var links=rim.ToDictionary(e=>e.From,e=>e.To);
        var walk=new List<CampusPoint>();
        var start=rim.First().From;
        var node=start;
        do {
            walk.Add(node);
            if(!links.Remove(node,out node))throw new CampusPlanError("boundary");
        } while(node!=start);
        if(links.Count!=0)throw new CampusPlanError("boundary");
        return CampusBoundary.Ring(walk.ToArray());
    }
}

