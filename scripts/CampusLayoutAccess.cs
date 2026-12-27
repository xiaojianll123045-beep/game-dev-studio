using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Globalization;

internal static class CampusPieces
{
    internal static readonly string[] Office = ["desk", "monitor", "partition", "plant", "art", "arcade", "keyboard_wall", "sculpture", "hologram"];
    internal static readonly string[] Gallery = ["plant", "art", "arcade", "keyboard_wall", "sculpture", "hologram"];
    // Only a loose exhibit has a bare gallery ID. A reskinned desk or a garage replica
    // retains its slot in Kind and must still occupy its physical footprint.
    internal static bool IsDecoration(CampusProp piece) => Gallery.Contains(piece.Kind, StringComparer.Ordinal);
    internal static bool IsWorkstation(CampusProp piece) => piece.Kind.StartsWith("Office/", StringComparison.Ordinal);
    internal static bool CatalogSeat(CampusProp p) => p.ComputerSeat == null && p.VisualId == OfficeFurniture.WorkstationId;
    internal static Vector3 FurnitureScale(CampusProp p) {
        float spacing=GarageSpacing(p);
        return spacing>0 ? new(Math.Min(1,spacing/1.4f),.96f,Math.Min(1,spacing/1.18f)) : Vector3.One;
    }
    // M10PlacePigment scales the catalogue mesh and raises it above the floor.
    internal static Vector3 SeatSurface(CampusProp p) => CatalogSeat(p)
        ? OfficeFurnitureModels.SeatOffset * new Vector3(1.18f,1.26f,1.18f) + Vector3.Up*.17f
        : new Vector3(0,.615f,.64f);
    internal static CampusProp WorkstationFootprint(CampusProp piece) => IsWorkstation(piece) &&
        CampusFacilityCatalog.FindArt(piece.VisualId) == null ? piece with { VisualId = "Office" } : piece;
    // Kind is the persisted furniture slot. Older saves use the bare slot for a positional override.
    internal static string Slot(CampusProp p) => p.Kind.Split('#', 2)[0];
    internal static string Skin(CampusProp p)
    {
        int cut=p.Kind.IndexOf('#');return cut<0?null:p.Kind[(cut+1)..];
    }
    internal static CampusProp PortableGarage(CampusProp p)=>p with {Kind=Art(p)+"/replica/"+p.Spacing.ToString("R",CultureInfo.InvariantCulture)};
    internal static float GarageSpacing(CampusProp p)
    {
        if(p.Kind.Contains("/garage/",StringComparison.Ordinal))return p.Spacing;
        var parts=p.Kind.Split('/');
        return parts.Length==3 && parts[1]=="replica" && float.TryParse(parts[2],CultureInfo.InvariantCulture,out float spacing) && float.IsFinite(spacing) && spacing>0?spacing:0;
    }
    internal static CampusProp Restore(CampusProp slot, CampusProp saved) => saved with {
        Kind=slot.Kind, VisualId=Skin(saved) ?? slot.VisualId, Spacing=slot.Spacing
    };
    internal static string Art(CampusProp p) => p.VisualId is {} skin && skin != OfficeFurniture.WorkstationId ? skin : p.Kind.Split('/')[0];
}

internal static partial class CampusLayoutAccess
{
    private const float Epsilon=.0001f;
    private static Vector2 Center(CampusProp p) => new(p.X,p.Z);
    private static float Distance(Vector2 p,Vector2 a,Vector2 b)
    {
        var d=b-a;
        return p.DistanceTo(a+d*Math.Clamp((p-a).Dot(d)/Math.Max(Epsilon*Epsilon,d.LengthSquared()),0,1));
    }
    private static bool Crosses(Vector2 a,Vector2 b,Vector2 c,Vector2 d) =>
        (b-a).Cross(c-a)*(b-a).Cross(d-a)<-Epsilon && (d-c).Cross(a-c)*(d-c).Cross(b-c)<-Epsilon;
    private static float SegmentGap(Vector2 a,Vector2 b,Vector2 c,Vector2 d) => Crosses(a,b,c,d)?0:
        Math.Min(Math.Min(Distance(a,c,d),Distance(b,c,d)),Math.Min(Distance(c,a,b),Distance(d,a,b)));
    internal static Vector2[] SurveyBounds(CampusProp p) => Bounds(p,renderedDesk:true);
    private static Vector2[] Bounds(CampusProp p, bool renderedDesk=false)
    {
        (float w,float back,float front)=CampusPieces.Art(p) switch {
            "desk" or "Office" => (1.36f,.42f,.89f), "Lab" => (1.52f,.46f,.46f), "Collaboration" => (1.54f,.78f,.78f),
            "Amenity" => (1.4f,.36f,.36f), "partition" or "keyboard_wall" => (1.4f,.23f,.23f),
            "hologram" => (1.6f,.55f,.55f), "keyboard" => (1.22f,.28f,.28f), "art" => (.92f,.46f,.25f),
            "arcade" => (.88f,.39f,.45f), "plant" => (.70f,.32f,.36f), _ => (.8f,.40f,.40f) };
        if(CampusFacilityCatalog.FindArt(CampusPieces.Art(p)) is {} facility)
            (w,back,front)=(facility.Width,facility.Back,facility.Front);
        // The computer renderer draws the same bench and chair for every bound office socket.
        if (renderedDesk && CampusPieces.IsWorkstation(p)) (w,back,front)=(1.36f,.42f,.89f);
        if (renderedDesk && CampusPieces.CatalogSeat(p)) (w,back,front)=(1.10f,.56f,.58f);
        var scale=CampusPieces.FurnitureScale(p);
        float sx=scale.X,sz=scale.Z;
        Vector2 Corner(float x,float z)=>Center(p)+new Vector2(x*sx,z*sz).Rotated(-Mathf.DegToRad(p.Angle));
        return [Corner(-w/2,-back),Corner(w/2,-back),Corner(w/2,front),Corner(-w/2,front)];
    }
    // Union of the bound desk (deep CRT and chair) and the unbound catalogue preview.
    private static Vector2[][] GarageBoxes(CampusProp p)
    {
        if (!CampusPieces.IsWorkstation(p)) return [Bounds(p)];
        Vector2 At(float x,float z) => Center(p)+new Vector2(x,z).Rotated(-Mathf.DegToRad(p.Angle));
        Vector2[] Part(float half,float back,float front) => [At(-half,back),At(half,back),At(half,front),At(-half,front)];
        return [Part(.68f,-.44f,.42f),Part(.55f,-.56f,.09f),Part(.34f,.06f,.89f)];
    }

    internal sealed class GarageLayout
    {
        private readonly List<(Vector2 A,Vector2 B,float Radius)> fixtures = new();
        internal readonly Vector2 Entrance;
        private readonly Vector2 size;

        internal GarageLayout(CampusRules rules, CampusSurveyView survey)
        {
            size=new(rules.StarterWidth,rules.StarterDepth);
            if (survey == null) {
                // CampusGarageArt service bench, M07 end cabinet, shelves, sill and shutter.
                fixtures.Add((new(0,2.27f),new(0,3.93f),.42f));
                fixtures.Add((new(0,4.045f),new(0,4.855f),.50f));
                fixtures.Add((new(0,.845f),new(0,1.835f),.35f));
                fixtures.Add((new(.49f,0),new(2.45f,0),.67f));
                fixtures.Add((new(2.76f,0),new(5.64f,0),.63f));
                Entrance=new(4.2f,.88f);
                return;
            }
            var ring=survey.Level.Outline;
            double x0=ring.Min(p=>p.X),z0=ring.Min(p=>p.Z);
            Vector2 Local(CampusPoint p)=>new((float)(p.X-x0),(float)(p.Z-z0));
            foreach(var run in survey.Level.Partitions??[]) fixtures.Add((Local(run.A),Local(run.B),.12f));
            var door=survey.Doors[0]; var at=Local(door.At);
            var normal=at.X<Epsilon ? Vector2.Right : at.X>size.X-Epsilon ? Vector2.Left :
                at.Y<Epsilon ? Vector2.Down : Vector2.Up;
            var half=normal.Orthogonal()*(float)(door.Width*.5);
            fixtures.Add((at-half,at+half,.32f));
            Entrance=at+normal*.6f;
            // Detector, sprinkler and lights are above the tallest monitor.
            foreach(var t in survey.Terminals.Where(t=>t.Kind=="extinguisher")) {
                var p=t.At is {} location ? Local(location) : size*.5f;
                fixtures.Add((p,p,.20f));
            }
        }

        // Unlike the campus hall, this room has one exterior door and no adjoining floor.
        internal Dictionary<string,Vector2[]> Routes(CampusProp[] pieces)
        {
            var result=new Dictionary<string,Vector2[]>();
            var obstacles=pieces.SelectMany(p=>GarageBoxes(p).Select(box=>(p.Kind,Box:box))).ToArray();
            const int scale=CommuteScale;
            Vector2 Point(Vector2I c)=>new((c.X+.5f)/scale,(c.Y+.5f)/scale);
            var free=new HashSet<Vector2I>();
            for(int x=0;x<size.X*scale;x++) for(int z=0;z<size.Y*scale;z++) {
                var cell=new Vector2I(x,z); var p=Point(cell);
                if(p.X<.3f || p.Y<.3f || p.X>size.X-.3f || p.Y>size.Y-.3f ||
                    fixtures.Any(f=>Distance(p,f.A,f.B)<f.Radius+WalkClearance) ||
                    obstacles.Any(o=>Hits(o.Box,p,p,WalkClearance))) continue;
                free.Add(cell);
            }
            var starts=free.Where(c=>Point(c).DistanceTo(Entrance)<.42f &&
                !fixtures.Any(f=>SegmentGap(Entrance,Point(c),f.A,f.B)<f.Radius) &&
                !obstacles.Any(o=>Hits(o.Box,Entrance,Point(c)))).OrderBy(c=>Point(c).DistanceSquaredTo(Entrance)).ToArray();
            if(starts.Length==0) return result;
            var root=starts[0]; var queue=new Queue<Vector2I>(); queue.Enqueue(root); free.Remove(root);
            var tree=new Dictionary<Vector2I,Vector2I>{{root,root}};
            Vector2I[] steps=[Vector2I.Right,Vector2I.Down,Vector2I.Left,Vector2I.Up];
            while(queue.TryDequeue(out var current)) foreach(var step in steps) {
                var next=current+step;
                if(!free.Remove(next)) continue;
                tree[next]=current; queue.Enqueue(next);
            }
            foreach(var desk in pieces.Where(CampusPieces.IsWorkstation)) {
                var forward=Vector2.Down.Rotated(-Mathf.DegToRad(desk.Angle));
                var seat=Center(desk)+forward*(CampusPieces.SeatSurface(desk).Z*CampusPieces.FurnitureScale(desk).Z);
                foreach(var cell in tree.Keys.Where(c=>Point(c).DistanceTo(seat)<.85f).OrderBy(c=>Point(c).DistanceSquaredTo(seat))) {
                    var end=Point(cell);
                    if((end-seat).Dot(forward)<-.025f || fixtures.Any(f=>SegmentGap(seat,end,f.A,f.B)<f.Radius+WalkClearance) ||
                        obstacles.Any(o=>o.Kind!=desk.Kind && Hits(o.Box,seat,end,WalkClearance))) continue;
                    var path=new List<Vector2>{end};
                    for(var c=cell;c!=root;) { c=tree[c]; path.Add(Point(c)); }
                    path.Reverse(); result[desk.Kind]=path.ToArray(); break;
                }
            }
            return result;
        }

        internal bool Fits(CampusProp piece, IEnumerable<CampusProp> others, Func<int, Rect2, bool> studioBlocked = null)
        {
            var boxes=GarageBoxes(piece);
            if (studioBlocked != null)
                foreach (var box in boxes)
                {
                    var min = new Vector2(box.Min(p => p.X), box.Min(p => p.Y));
                    var max = new Vector2(box.Max(p => p.X), box.Max(p => p.Y));
                    if (studioBlocked(1, new Rect2(min, max - min))) return false;
                }
            if(boxes.Any(box=>box.Any(v=>!v.IsFinite() || v.X<.15f || v.Y<.15f || v.X>size.X-.15f || v.Y>size.Y-.15f) ||
                fixtures.Any(f=>Hits(box,f.A,f.B,f.Radius)))) return false;
            return !others.SelectMany(GarageBoxes).Any(other=>boxes.Any(box=>Overlap(box,other)));
        }
    }

    private static bool Overlap(Vector2[] a,Vector2[] b)
    {
        foreach(var rect in new[]{a,b})for(int i=0;i<2;i++){
            var axis=(rect[i+1]-rect[i]).Orthogonal();
            if(a.Max(v=>v.Dot(axis))<=b.Min(v=>v.Dot(axis))+Epsilon || b.Max(v=>v.Dot(axis))<=a.Min(v=>v.Dot(axis))+Epsilon)return false;
        }
        return true;
    }
    private static bool Hits(Vector2[] box,Vector2 a,Vector2 b,float margin=.08f)
    {
        if(Geometry2D.IsPointInPolygon(a,box)||Geometry2D.IsPointInPolygon(b,box))return true;
        for(int i=0;i<4;i++)if(SegmentGap(a,b,box[i],box[(i+1)%4])<margin)return true;
        return false;
    }
    private static (Vector2 A, Vector2 B) DoorSpan(CampusRoomEdge edge)
    {
        var mid = (edge.A + edge.B) * .5f;
        var half = (edge.B - edge.A).Normalized() * .40f;
        return (mid - half, mid + half);
    }
    // Keep the visible corridor entrance and the interior approach clear, including oblique polygon fronts.
    private static IEnumerable<(Vector2,Vector2)> Doors(CampusRules r,IEnumerable<CampusRoom> rooms,IReadOnlySet<CampusRoom> skip=null)
    {
        var all=rooms.ToArray();
        foreach(var room in all.Where(s=>s.Units>=0 && skip?.Contains(s)!=true))foreach(var edge in CampusRoomEdges.For(room,all,r.RoomDepth,r.FloorDepth-r.RoomDepth)){
            if(!edge.Opening)continue;
            yield return DoorSpan(edge);
        }
    }
    internal static bool FitsProp(CampusRules r,CampusInterior i,Vector2 p,CampusProp[] furniture,CampusProp ignore=null) =>
        FitsPiece(r,i,(ignore??new CampusProp("plant",p.X,p.Y,0)) with {X=p.X,Z=p.Y},furniture,ignore);
    internal static bool FitsPiece(CampusRules r,CampusInterior style,CampusProp piece,IEnumerable<CampusProp> furniture,CampusProp ignore=null,IEnumerable<CampusRoom> rooms=null,bool gallery=false,IReadOnlySet<CampusRoom> skipEdges=null)
    {
        var box=Bounds(piece);
        if(box.Any(v=>!v.IsFinite()||v.X<0||v.X>r.FloorWidth||v.Y<0||v.Y>(gallery?12.32f:r.FloorDepth)))return false;
        if(!gallery && box.Min(v=>v.Y)<r.FloorDepth-r.RoomDepth && box.Max(v=>v.Y)>r.RoomDepth)return false;
        if(!gallery && rooms!=null && rooms.Any(s=>s.Units<0 && Overlap(box,CorridorBox(s))))return false;
        float reach=box.Max(v=>v.DistanceTo(Center(piece)))+1.8f;
        var others=gallery?style.GalleryProps:furniture.Concat(style.Props);
        if(others.Any(p=>!ReferenceEquals(p,ignore) && Center(p).DistanceSquaredTo(Center(piece))<reach*reach && Overlap(box,Bounds(p))))return false;
        return gallery || (!style.Walls.Any(w=>Hits(box,new(w.X,w.Z),new(w.EndX,w.EndZ))) &&
            (rooms==null||!RoomBarriers(r,rooms,skipEdges).Concat(Doors(r,rooms,skipEdges)).Any(edge=>Hits(box,edge.Item1,edge.Item2))));
    }
    private static IEnumerable<(Vector2,Vector2)> RoomBarriers(CampusRules r,IEnumerable<CampusRoom> rooms,IReadOnlySet<CampusRoom> skip=null)
    {
        var all=rooms.ToArray();
        foreach(var room in all.Where(s=>s.Units>=0 && skip?.Contains(s)!=true))foreach(var edge in CampusRoomEdges.For(room,all,r.RoomDepth,r.FloorDepth-r.RoomDepth))
            if(!edge.Opening)yield return (edge.A,edge.B);
    }
    internal static bool TouchesManagedOffice(CampusProp exhibit, IEnumerable<CampusRoom> rooms)
    {
        var box = Bounds(exhibit);
        var area = new Rect2(box[0], Vector2.Zero);
        foreach (var corner in box) area = area.Expand(corner);
        area = area.Grow(WalkClearance);
        return rooms.Any(r => area.Intersects(new Rect2(r.X,r.Z,r.Width,r.Depth), true));
    }
    internal static bool ClearsNewRoom(CampusRules rules, CampusRoom room, CampusRoom[] spaces, CampusProp[] existing)
    {
        var boxes = existing.Select(p => Bounds(p)).ToArray();
        foreach (var edge in CampusRoomEdges.For(room, spaces, rules.RoomDepth, rules.FloorDepth - rules.RoomDepth)) {
            var (a,b) = edge.Opening ? DoorSpan(edge) : (edge.A,edge.B);
            if (boxes.Any(box => Hits(box, a, b))) return false;
        }
        return true;
    }
    internal static bool CanWall(CampusRules r,CampusInterior interior,Vector2 a,Vector2 b,CampusProp[] furniture,IEnumerable<CampusRoom> rooms=null)
    {
        bool OnFloor(Vector2 p)=>p.IsFinite()&&p.X>=0&&p.X<=r.FloorWidth&&p.Y>=0&&p.Y<=r.FloorDepth;
        if(!OnFloor(a)||!OnFloor(b)||a.DistanceSquaredTo(b)<.25f || Math.Min(a.Y,b.Y)<r.FloorDepth-r.RoomDepth && Math.Max(a.Y,b.Y)>r.RoomDepth)return false;
        if(furniture.Concat(interior.Props).Any(x=>Hits(Bounds(x),a,b)))return false;
        if(rooms!=null && Doors(r,rooms).Any(e=>SegmentGap(a,b,e.Item1,e.Item2)<.4f))return false;
        if(rooms!=null && rooms.Any(s=>s.Units<0 && Hits(CorridorBox(s),a,b,.01f)))return false;
        var barriers=rooms==null?Array.Empty<(Vector2,Vector2)>():RoomBarriers(r,rooms).ToArray();
        var existing=interior.Walls.Select(w=>(new Vector2(w.X,w.Z),new Vector2(w.EndX,w.EndZ))).Concat(barriers).ToArray();
        foreach(var (c,d) in existing){
            if(Crosses(a,b,c,d))return false;
            var dir=(b-a).Normalized();if(Math.Abs(dir.Cross(c-a))<.14f && Math.Abs(dir.Cross(d-a))<.14f){
                float u=(c-a).Dot(dir),v=(d-a).Dot(dir);
                if(Math.Min(a.DistanceTo(b),Math.Max(u,v))-Math.Max(0,Math.Min(u,v))>.02f)return false;}}
        return (rooms==null || Walkable(r,rooms.ToArray(),[..interior.Walls,new(a.X,a.Y,b.X,b.Y,2)],furniture.Concat(interior.Props))) && Connected(r,[..existing.Select(e=>new CampusWall(e.Item1.X,e.Item1.Y,e.Item2.X,e.Item2.Y,2)),new(a.X,a.Y,b.X,b.Y,2)]);
    }
    private static bool Connected(CampusRules r,CampusWall[] walls)
    {
        var seen=new bool[r.FloorWidth,r.FloorDepth]; var queue=new Queue<(int X,int Z)>();int open=0,visited=0;
        for(int x=0;x<r.FloorWidth;x++)for(int z=0;z<r.FloorDepth;z++){
            var p=new Vector2(x+.5f,z+.5f);if(walls.Any(w=>Distance(p,new(w.X,w.Z),new(w.EndX,w.EndZ))<.34f)){seen[x,z]=true;continue;}
            open++;if(z==r.RoomDepth){queue.Enqueue((x,z));seen[x,z]=true;}}
        (int X,int Z)[] dirs=[(1,0),(-1,0),(0,1),(0,-1)];
        while(queue.TryDequeue(out var p)){visited++;foreach(var d in dirs){int x=p.X+d.X,z=p.Z+d.Z;
            if(x<0||z<0||x>=r.FloorWidth||z>=r.FloorDepth||seen[x,z])continue;
            if(walls.Any(w=>SegmentGap(new(p.X+.5f,p.Z+.5f),new(x+.5f,z+.5f),new(w.X,w.Z),new(w.EndX,w.EndZ))<Epsilon))continue;
            seen[x,z]=true;queue.Enqueue((x,z));}}
        return open==visited;
    }
}
