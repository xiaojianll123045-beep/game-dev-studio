using System;
using System.Linq;
using System.Collections.Generic;
using Godot;

public partial class GameManager
{
    private static string SurveyDesk(WorkplaceSeat seat)=>$"Office/site/{-seat.Floor}/{seat.Room}/{seat.Number}";
    partial void SurveyWorkPopulation(CampusFloor floor,ref CampusPopulation? population) {
        if(floor.TitleId==0)return;
        var site=Estate.Sites().FirstOrDefault(s=>s.Id==floor.TitleId);if(site==null){population=new CampusPopulation([],0,0,0);return;}
        var rooms=site.Facts.Rooms.Where(r=>r.Level==floor.PlanLevel && site.Usable(r)).Select(r=>r.Id).ToHashSet();
        var people=_empMgr.Employees.Where(e=>WorkplaceAttendance(e) is {} k && k.Floor==-site.Id && !IsStudioSeat(k) && rooms.Contains(k.Room)).OrderByDescending(e=>e.IsFounder || e.IsChiefArchitect).ThenByDescending(e=>e.CanMentor).ThenBy(e=>e.Id).ToArray();
        var named=people.Take(30).Select(e=>MakeCampusActor(e,SurveyDesk(_workplace.People[e.Id].Occupied.Value))).ToArray();
        population=new CampusPopulation(named,people.Length+rooms.Sum(r=>WorkplaceRoomStaff(-site.Id,r)),0,0);
    }
    private CampusSurveyView SurveyWorkDesks(CampusTitle site,CampusSurveyView view) {
        if(_workplace==null || !site.Available)return view;
        var desks=new List<CampusProp>();var routes=new Dictionary<string,Vector3[]>();
        var level=view.Level;double x0=level.Outline.Min(p=>p.X),z0=level.Outline.Min(p=>p.Z),w=level.Outline.Max(p=>p.X)-x0,d=level.Outline.Max(p=>p.Z)-z0;
        float scale=(float)Math.Min(22/w,13/d);
        Vector3 Project(CampusPoint p,double h)=>new(12+(float)(p.X-x0-w/2)*scale,.754f+(.025f+(float)h)*scale,7+(float)(p.Z-z0-d/2)*scale);
        CampusPoint Plan(float x,float z)=>new(x0+w/2+(x-12)/scale,z0+d/2+(z-7)/scale);
        var blocked=level.Voids.ToList();
        foreach(var opening in view.Doors.Concat(view.PassingLifts)) {
            if(opening.Kind=="skybridge" || CampusConstructionProjection.In(opening.Kind,CampusConstructionProjection.Doors)) continue;
            var shaft=BuildRules.Lifts.FirstOrDefault(l=>l.Id==opening.Kind)?.ShaftM;
            double sw=shaft?[0]??1,sd=shaft?[1]??1;
            blocked.Add(CampusBoundary.Box(opening.At.X-sw/2,opening.At.Z-sd/2,sw,sd));
        }
        if(view.Interior is {} interior) {
            foreach(var p in interior.Props.Concat(interior.MovedFurniture))
                blocked.Add(CampusLayoutAccess.SurveyBounds(p).Select(c=>Plan(c.X,c.Y)).ToArray());
            foreach(var wall in interior.Walls) if(wall.X!=wall.EndX || wall.Z!=wall.EndZ)
                blocked.Add(CampusBoundary.BridgeDeck(Plan(wall.X,wall.Z),Plan(wall.EndX,wall.EndZ),.18/scale));
        }
        foreach(var run in level.Partitions??[]) if(run.A!=run.B) blocked.Add(CampusBoundary.BridgeDeck(run.A,run.B,.20));
        var levels=site.Layout.Levels.ToDictionary(l=>l.Id);var spaces=site.Layout.Spaces.ToDictionary(r=>r.Id);
        double Altitude(CampusLevelPlan target)=>site.Layout.Levels.Where(l=>l.Building==target.Building && l.Storey<target.Storey).Sum(l=>l.Height);
        double cut=Altitude(level);
        var lease=site.Facts.HostLease;
        CampusPoint publicEntry=default;
        if(lease!=null) {
            var landing=CampusBoundary.Ring(spaces[lease.LandingSpace].Outline);
            var exterior=CampusBoundary.Ring(levels[lease.Level].Outline);
            var entry=(from edge in CampusBoundary.Edges(landing)
                       from span in CampusFootprint.Shared(edge.A,edge.B,exterior)
                       select (edge.A,edge.B,span)).First();
            double dx=entry.B.X-entry.A.X,dz=entry.B.Z-entry.A.Z;
            double fraction=(entry.span.From+entry.span.To)/(2*Math.Sqrt(dx*dx+dz*dz));
            publicEntry=new(entry.A.X+dx*fraction,entry.A.Z+dz*fraction);
        }
        foreach(var room in view.Spaces) {
            var fact=site.Facts.Rooms.First(r=>r.Id==room.Id);if(fact.Use!="Office" || !site.Usable(fact) || fact.Capacity<=0)continue;
            var path=CampusEgress.WalkingRoute(site,room.Id);
            if(path.Length==0)continue;
            var holes=room.Cutouts.Concat(blocked).ToArray();
            var prefix=new List<Vector3>();CampusPoint arrival=publicEntry;
            int current=lease?.LandingSpace??0;
            if(lease!=null)prefix.Add(Project(arrival,Altitude(levels[lease.Level])-cut));
            foreach(var edge in path) {
                bool forward=current==edge.From;
                int next=forward?edge.To:edge.From;
                var enter=forward?edge.At:edge.Far??edge.At;
                var leave=forward?edge.Far??edge.At:edge.At;
                if(current!=0) {
                    var previous=spaces[current];double before=Altitude(levels[previous.Level])-cut;
                    foreach(var p in SurveyIndoorPath(previous.Outline,arrival,enter))prefix.Add(Project(p,before));
                } else if(prefix.Count==0) {
                    var gate=site.Boundary.MinBy(p=>Math.Pow(p.X-enter.X,2)+Math.Pow(p.Z-enter.Z,2));
                    prefix.Add(Project(gate,Altitude(levels[spaces[next].Level])-cut));
                }
                var landingLevel=spaces[next==0?current:next].Level;
                prefix.Add(Project(leave,Altitude(levels[landingLevel])-cut));
                arrival=leave;current=next;
            }
            // Reserve full desks, chairs and clearance in projected units, then validate in plan metres.
            var seats=Enumerable.Range(1,Math.Min(fact.Capacity,30)).Concat(_workOccupants.Keys
                .Where(k=>k.Floor==-site.Id && k.Room==room.Id).Select(k=>k.Number)).Distinct()
                .OrderByDescending(n=>_workOccupants.ContainsKey(new(-site.Id,room.Id,n))).ThenBy(n=>n).ToArray();
            var corners=room.Outline.Select(p=>Project(p,0)).ToArray();
            float west=corners.Min(c=>c.X),east=corners.Max(c=>c.X),north=corners.Min(c=>c.Z),south=corners.Max(c=>c.Z);
            var placed=new List<(string Key,CampusPoint Seat,CampusPoint[] Footprint)>();
            for(float z=north+.60f;z+.99f<=south && placed.Count<seats.Length;z+=1.85f)
            for(float x=west+.81f;x+.81f<=east && placed.Count<seats.Length;x+=1.62f) {
                var corner=Plan(x-.80f,z-.56f);
                var box=CampusBoundary.Box(corner.X,corner.Z,1.60/scale,1.54/scale);
                if(!CampusBoundary.Covers(room.Outline,box) || holes.Any(hole=>CampusBoundary.Overlap(hole,box)))continue;
                if(view.Doors.Any(o=>(o.From==room.Id || o.To==room.Id) && CampusBoundary.Inside(box,o.At)))continue;
                int number=seats[placed.Count];var key=SurveyDesk(new(-site.Id,room.Id,number));
                desks.Add(new(key,x,z,0){VisualId="Office"});
                placed.Add((key,Plan(x,z+.64f),box));
            }
            foreach(var item in placed) {
                var end=SurveyIndoorPath(room.Outline,arrival,item.Seat).ToArray();
                if(end.Length==0)continue;
                var points=prefix.Concat(end.Select(p=>Project(p,0))).ToArray();
                var barriers=holes.Concat(placed.Where(p=>p.Key!=item.Key).Select(p=>p.Footprint)).ToArray();
                bool clear=true;
                for(int j=1;j<points.Length && clear;j++) {
                    var a=points[j-1];var b=points[j];
                    if(Math.Abs(a.Y-b.Y)>.001f || Math.Abs(a.Y-(.754f+.025f*scale))>.001f || a.DistanceSquaredTo(b)<.000001f)continue;
                    var lane=CampusBoundary.BridgeDeck(Plan(a.X,a.Z),Plan(b.X,b.Z),.34/scale);
                    clear=!barriers.Any(hole=>CampusBoundary.Overlap(hole,lane));
                }
                if(clear)routes[item.Key]=points;
            }
        }
        return view with {WorkDesks=desks.ToArray(),Commutes=routes};
    }
    // Visibility graph inside a concave room. Intersections split each candidate into intervals for exact inside/outside classification.
    private static IEnumerable<CampusPoint> SurveyIndoorPath(CampusPoint[] ring,CampusPoint start,CampusPoint end) {
        Vector2 V(CampusPoint p)=>new((float)p.X,(float)p.Z);
        bool Visible(CampusPoint a,CampusPoint b) {
            if(a==b)return true;var x=V(a);var direction=V(b)-x;var cuts=new SortedSet<float>{0,1};
            foreach(var edge in CampusBoundary.Edges(ring)) {var e=V(edge.B)-V(edge.A);float cross=direction.Cross(e);if(Math.Abs(cross)<1e-7f)continue;
                float t=(V(edge.A)-x).Cross(e)/cross,u=(V(edge.A)-x).Cross(direction)/cross;if(t>0 && t<1 && u>=0 && u<=1)cuts.Add(t);}
            var values=cuts.ToArray();for(int i=1;i<values.Length;i++){var p=x+direction*((values[i-1]+values[i])*.5f);var q=new CampusPoint(p.X,p.Y);if(!CampusBoundary.Inside(ring,q) && !CampusBoundary.Edges(ring).Any(e=>CampusBoundary.On(e.A,e.B,q)))return false;}
            return true;
        }
        if(Visible(start,end))return new[]{end};
        var points=new[]{start,end}.Concat(ring).ToArray();var parents=new Dictionary<int,int>{{0,-1}};var queue=new Queue<int>();queue.Enqueue(0);
        while(queue.TryDequeue(out int from) && !parents.ContainsKey(1))for(int i=1;i<points.Length;i++)if(!parents.ContainsKey(i) && Visible(points[from],points[i])){parents[i]=from;queue.Enqueue(i);}
        var result=new List<CampusPoint>();if(parents.ContainsKey(1))for(int i=1;i>0;i=parents[i])result.Add(points[i]);result.Reverse();return result;
    }
}
internal partial class CampusView {
    partial void UseSurveyCommutes(CampusRenderSnapshot s,ref bool used) {
        if(s.Survey==null)return;used=true;
        for(int i=0;i<_actors.Length;i++)if(_actors[i].Person?.Desk is {} key && s.Survey.Commutes.TryGetValue(key,out var path))_commutes[i]=path;
    }
}
