using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

internal static partial class CampusLayoutAccess
{
    private static Vector2[] CorridorBox(CampusRoom s) => [new(s.X,s.Z),new(s.X+s.Width,s.Z),
        new(s.X+s.Width,s.Z+s.Depth),new(s.X,s.Z+s.Depth)];

    // Finer sampling resolves the clear aisle beside a desk in a two-metre office.
    // Construction and escape checks keep their original quarter-metre grid.
    internal const int CommuteScale = 6;
    private const float WalkClearance = .20f;
    internal sealed class DeskRoutes
    {
        internal Dictionary<Vector2I, Vector2I> Paths { get; } = new();
        private readonly (Vector2 A, Vector2 B)[] barriers;
        private readonly (CampusProp Piece, Vector2[] Box)[] obstacles;

        internal DeskRoutes(CampusRules rules, int floor, CampusRoom[] spaces, IEnumerable<CampusWall> walls,
            IEnumerable<CampusProp> furniture)
        {
            // The garage provides walkable floor but is not a neighbouring room in
            // DrawCampusRoomShells. Adding it to door generation opens a path through a visible wall.
            var shells = RoomBarriers(rules, spaces);
            if (floor == 1) {
                var garage = new CampusRoom(CampusUse.Office, 0, 0, 6, rules.RoomDepth, 0);
                spaces = [..spaces, garage];
                shells = shells.Concat(RoomBarriers(rules, [garage]));
            }
            var solid = furniture.Where(p => !CampusPieces.IsDecoration(p)).ToArray();
            barriers = shells.Concat(WallSegments(walls)).ToArray();
            obstacles = solid.Select(p => (p, Bounds(p, renderedDesk:true))).ToArray();
            SampleWalkways(rules, spaces, barriers, obstacles.Select(o => o.Box), Paths);
        }

        internal bool ChairApproach(CampusProp desk, out Vector2I cell)
        {
            var forward = new Vector2(0, 1).Rotated(-Mathf.DegToRad(desk.Angle));
            float scale=CampusPieces.FurnitureScale(desk).Z;
            var chair=Center(desk)+forward*(CampusPieces.SeatSurface(desk).Z*scale);
            var target=Center(desk)+forward*((CampusPieces.CatalogSeat(desk)?.58f:.89f)*scale+.28f);
            var origin = new Vector2I(Mathf.FloorToInt(target.X * CommuteScale), Mathf.FloorToInt(target.Y * CommuteScale));
            cell = default;
            float best = float.PositiveInfinity;
            for (int dx = -2; dx <= 2; dx++) for (int dz = -2; dz <= 2; dz++) {
                var point = origin + new Vector2I(dx, dz);
                var end = new Vector2((point.X + .5f) / CommuteScale, (point.Y + .5f) / CommuteScale);
                var delta = end - target;
                float distance = delta.LengthSquared();
                if (distance >= best || Math.Abs(delta.Dot(forward)) > .11f || !Paths.ContainsKey(point)) continue;
                // The final step leaves the path grid to sit down. It may enter only this desk's box.
                if (barriers.Any(b => SegmentGap(chair, end, b.A, b.B) < .08f) ||
                    obstacles.Any(o => o.Piece.Kind != desk.Kind && Hits(o.Box, chair, end))) continue;
                best = distance;
                cell = point;
            }
            return float.IsFinite(best);
        }
    }

    private static IEnumerable<(Vector2,Vector2)> WallSegments(IEnumerable<CampusWall> walls) =>
        walls.Select(w => (new Vector2(w.X,w.Z), new Vector2(w.EndX,w.EndZ)));

    internal static bool Walkable(CampusRules rules,CampusRoom[] spaces,IEnumerable<CampusWall> walls,IEnumerable<CampusProp> furniture) =>
        SampleWalkways(rules, spaces, RoomBarriers(rules, spaces).Concat(WallSegments(walls)), furniture.Select(p => Bounds(p)), null);

    // Sample only declared circulation space. Unzoned floor cannot bypass a blocked connecting room.
    private static bool SampleWalkways(CampusRules rules, CampusRoom[] spaces, IEnumerable<(Vector2,Vector2)> barriers,
        IEnumerable<Vector2[]> boxes, Dictionary<Vector2I,Vector2I> paths)
    {
        if(spaces.Length==0)return true;
        int scale=paths==null?4:CommuteScale;
        int width=rules.FloorWidth*scale,depth=rules.FloorDepth*scale;
        var owner=new int[width,depth];var visited=new bool[width,depth];
        void Paint(Rect2 area,Func<Vector2,bool> inside,int value){
            int x0=Math.Max(0,Mathf.FloorToInt(area.Position.X*scale)),z0=Math.Max(0,Mathf.FloorToInt(area.Position.Y*scale));
            int x1=Math.Min(width,Mathf.CeilToInt(area.End.X*scale)),z1=Math.Min(depth,Mathf.CeilToInt(area.End.Y*scale));
            for(int x=x0;x<x1;x++)for(int z=z0;z<z1;z++)if(inside(new((x+.5f)/scale,(z+.5f)/scale)))owner[x,z]=value;
        }
        for(int i=0;i<spaces.Length;i++){
            var s=spaces[i];Paint(new(s.X,s.Z,s.Width,s.Depth),p=>s.Outline==null || CampusFootprint.Contains(s.Outline,new(p.X,p.Y)),i+1);
        }
        int main=spaces.Length+1;
        Paint(new(0,rules.RoomDepth,rules.FloorWidth,rules.FloorDepth-2*rules.RoomDepth),_=>true,main);
        void Block(Vector2 a,Vector2 b)=>Paint(new Rect2(a,b-a).Abs().Grow(WalkClearance),p=>Distance(p,a,b)<WalkClearance,0);
        foreach(var (a,b) in barriers)Block(a,b);
        foreach(var box in boxes){
            var area=new Rect2(box[0],Vector2.Zero);foreach(var v in box)area=area.Expand(v);
            Paint(area.Grow(WalkClearance),p=>Geometry2D.IsPointInPolygon(p,box),0);
            for(int i=0;i<4;i++)Block(box[i],box[(i+1)%4]);
        }
        var queue=new Queue<(int X,int Z)>();var reached=new bool[main+1];
        Vector2I parent=new(-1,-1);
        void Visit(int x,int z){
            if(x<0 || z<0 || x>=width || z>=depth || owner[x,z]==0 || visited[x,z])return;
            if(paths!=null) paths[new(x,z)]=parent;
            visited[x,z]=true;reached[owner[x,z]]=true;queue.Enqueue((x,z));
        }
        Visit(width-1,(rules.FloorDepth*scale)/2);
        while(queue.TryDequeue(out var p)){parent=new(p.X,p.Z);Visit(p.X-1,p.Z);Visit(p.X+1,p.Z);Visit(p.X,p.Z-1);Visit(p.X,p.Z+1);}
        return reached.Skip(1).All(v=>v);
    }
}
