using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

// Openings are derived from the same boundaries for all four tiers and after loading an old floor.
internal readonly record struct CampusRoomEdge(Vector2 A,Vector2 B,bool Opening);
internal static class CampusRoomEdges
{
    internal static IEnumerable<CampusRoomEdge> For(CampusRoom room,IReadOnlyList<CampusRoom> rooms,int corridorMin,int corridorMax,IReadOnlyList<CampusPoint> doors=null)
    {
        var outline=CampusFootprint.Boundary(room);
        for(int i=0;i<outline.Length;i++){
            var start=outline[i];var end=outline[(i+1)%outline.Length];
            Vector2 a=new((float)start.X,(float)start.Z),b=new((float)end.X,(float)end.Z);
            float length=a.DistanceTo(b);if(length<.001f)continue;
            var dir=(b-a)/length; var openings=new List<(float From,float To)>();
            void AddOpening(float from,float to){if(to-from<.99999f)return;float mid=(from+to)/2,half=Math.Min(.625f,(to-from)/2);openings.Add((mid-half,mid+half));}
            if (doors != null)
            {
                foreach (var point in doors.Where(p => CampusBoundary.On(start, end, p)))
                {
                    float mid = a.DistanceTo(new((float)point.X, (float)point.Z));
                    if (mid >= .45f && length - mid >= .45f)
                        openings.Add((Math.Max(0, mid - .5f), Math.Min(length, mid + .5f)));
                }
            }
            else if(a.Y==b.Y && (a.Y==corridorMin||a.Y==corridorMax))AddOpening(0,length);
            else foreach(var neighbor in rooms){
                if(room.Equals(neighbor))continue;
                foreach(var gap in CampusFootprint.Shared(start,end,CampusFootprint.Boundary(neighbor)))AddOpening((float)gap.From,(float)gap.To);
            }
            float cursor=0;
            foreach(var gap in openings.OrderBy(g=>g.From)){
                if(gap.From>cursor)yield return new(a+dir*cursor,a+dir*gap.From,false);
                if(gap.To>cursor)yield return new(a+dir*Math.Max(cursor,gap.From),a+dir*gap.To,true);
                cursor=Math.Max(cursor,gap.To);
            }
            if(length>cursor+.001f)yield return new(a+dir*cursor,b,false);
        }
    }
}

internal partial class CampusView
{
    internal void DrawCampusRoomShells(CampusRoom[] rooms)
    {
        var spaces=rooms.Concat(_snapshot.Corridors.Select(c=>c.Shape)).ToArray();
        foreach(var room in spaces){
            if(room.Units<0){Box(room.X+room.Width*.5f,.17f,room.Z+room.Depth*.5f,room.Width,.035f,room.Depth,"a2aba2");continue;}
            string tint=room.Use switch {CampusUse.Lab=>"8aa7aa",CampusUse.Collaboration=>"a6a99a",CampusUse.Amenity=>"a6b081",_=>"c6ad87"};
            if(room.Outline is {} points){
                for(int x=room.X;x<room.X+room.Width;x++)for(int z=room.Z;z<room.Z+room.Depth;z++)
                    if(CampusFootprint.Contains(points,new(x+.5,z+.5)))Box(x+.5f,.14f,z+.5f,1,.1f,1,tint);
            }else Box(room.X+room.Width/2f,.14f,room.Z+room.Depth/2f,room.Width-.1f,.1f,room.Depth-.1f,tint);
            foreach(var edge in CampusRoomEdges.For(room,spaces,_snapshot.LegacyRetrofit?.CorridorStart ?? 6,
                _snapshot.LegacyRetrofit?.CorridorEnd ?? 8,_snapshot.LegacyRetrofit?.Doors)){
                if(edge.Opening)continue;
                var mid=(edge.B+edge.A)*.5f;var delta=edge.B-edge.A;
                float yaw=-Mathf.RadToDeg(delta.Angle());
                Box(mid.X,1.10f,mid.Y,delta.Length(),.055f,.16f,"d7c6a8",yaw);
                Box(mid.X,.22f,mid.Y,delta.Length(),.12f,.145f,"74796c",yaw);
                Box(mid.X,.59f,mid.Y,delta.Length(),1,.13f,LegacyWallColor(_snapshot.LegacyRetrofit?.Wall),-Mathf.RadToDeg(delta.Angle()));
            }
        }
    }
}
