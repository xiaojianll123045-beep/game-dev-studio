using Godot;
using System;
using System.Linq;
using System.Collections.Generic;

public partial class GameManager { internal static CampusRules WorkplaceRouteRules => CR; }
internal partial class CampusView
{
    private void BuildWorkplaceCommutes(CampusRenderSnapshot s) {
        _commutes=new Vector3[_actors.Length][];
        if(s.Gallery || _actors.Length==0 || _actors.All(a=>a.Seated && a.Person?.Desk==null)) return;
        var frame = StudioFloorPose(s);
        if (s.StudioPaths is { Count: > 0 })
            for (int i=0;i<_actors.Length;i++) {
                var actor = _actors[i];
                if (actor.Desk == null || !s.StudioPaths.TryGetValue(actor.Desk,out var lane)) continue;
                var final = actor.Anchor; final.Y = frame.Origin.Y + .779f * actor.Scale;
                _commutes[i] = lane.Select(p => frame * new Vector3(p.X,.779f,p.Y)).Append(final).ToArray();
            }
        bool surveyed=false; UseSurveyCommutes(s,ref surveyed);
        if(surveyed) {
            // Only use checked final-floor portions of the surveyed walking lanes.
            if(_actors.Any(a=>a.Exiting)) {
                var lane=s.Survey.Commutes.Values.OrderByDescending(p=>p.Length).FirstOrDefault()?.Reverse().ToArray();
                for(int i=0;i<_actors.Length;i++) if(_actors[i].Exiting) _commutes[i]=lane;
            }
            PlaceStanders(s.Survey.Commutes.Values.Where(p=>p.Length>1)
                .SelectMany(p=>p.Reverse().TakeWhile(v=>Math.Abs(v.Y-p[^1].Y)<.001f).Skip(1)));
            return;
        }
        var rules=GameManager.WorkplaceRouteRules;
        if(s.StarterGarage) {
            var layout=new CampusLayoutAccess.GarageLayout(rules,s.GarageSurvey);
            var paths=layout.Routes(s.Furniture);
            if (_actors.Any(a=>!a.Seated && !a.Exiting)) {
                IEnumerable<Vector3> FreeGaragePoints() {
                    for(float z=.6f;z<rules.StarterDepth;z+=.85f)
                    for(float x=.6f;x<rules.StarterWidth;x+=.85f)
                        if(layout.Fits(new CampusProp("plant",x,z,0),s.Furniture.Concat(s.Props)))
                            yield return new(x,.779f,z);
                }
                PlaceStanders(FreeGaragePoints());
            }
            var outbound=paths.Values.OrderByDescending(p=>p.Length).FirstOrDefault();
            for(int i=0;i<_actors.Length;i++) {
                if(_actors[i].Exiting) {
                    if(outbound!=null) _commutes[i]=outbound.Reverse().Select(v=>new Vector3(v.X,.779f,v.Y)).ToArray();
                    continue;
                }
                var actor=_actors[i];
                if(actor.Person?.Desk is not {} key || actor.Person.Retiring || !paths.TryGetValue(key,out var path)) continue;
                var anchor=actor.Anchor; anchor.Y=.754f+.025f;
                _commutes[i]=path.Select(p=>new Vector3(p.X,anchor.Y,p.Y)).Append(anchor).ToArray();
            }
            return;
        }
        var spaces=s.Rooms.Concat(s.Corridors.Select(c=>c.Shape)).ToArray();
        var walls = s.Walls.AsEnumerable();
        if (s.Studios != null) walls = walls.Concat(s.Studios.WallSegments.Select(w =>
            new CampusWall(w.From.X,w.From.Y,w.To.X,w.To.Y,2.4f)));
        var routes=new CampusLayoutAccess.DeskRoutes(rules,s.Floor,spaces,walls,s.Furniture.Concat(s.Props));
        var tree=routes.Paths;
        var desks=s.Furniture.Where(CampusPieces.IsWorkstation).ToDictionary(p=>p.Kind);
        const int scale=CampusLayoutAccess.CommuteScale;
        PlaceStanders(tree.Keys.Select(c=>new Vector3((c.X+.5f)/scale,.944f,(c.Y+.5f)/scale)));
        if(tree.Count==0)return;
        if(_actors.Any(a=>a.Exiting)) {
            // Follow the validated aisle back to the door, including bends around moved desks.
            var start=tree.Keys.MinBy(c=>Math.Abs(c.X-4*scale)+Math.Abs(c.Y-rules.FloorDepth*scale/2));
            var exitLane=new List<Vector3>();
            while(tree.TryGetValue(start,out var parent)) {
                exitLane.Add(new((start.X+.5f)/scale,.944f,(start.Y+.5f)/scale));
                start=parent;
            }
            var lane=exitLane.ToArray();
            for(int i=0;i<_actors.Length;i++) if(_actors[i].Exiting) _commutes[i]=lane;
        }
        int level=s.Blocks.Select(b=>Array.IndexOf(b.FloorIds,s.Floor)).Where(i=>i>=0).DefaultIfEmpty().First();
        float doorX=rules.FloorWidth, hallZ=rules.FloorDepth*.5f;
        for(int i=0;i<_actors.Length;i++) {
            var actor=_actors[i];if(actor.Person?.Desk==null || actor.Person.Retiring) continue;
            if(!desks.TryGetValue(actor.Person.Desk,out var desk) || !routes.ChairApproach(desk,out var cell)) continue;
            // A blocked last step must never fall back to an unchecked straight line.
            var anchor=actor.Anchor;
            anchor.Y=.754f+(s.StarterGarage?.025f:.19f);
            var indoor=new List<Vector3>();
            while(tree.TryGetValue(cell,out var prev)) {indoor.Add(new((cell.X+.5f)/scale,anchor.Y,(cell.Y+.5f)/scale));cell=prev;}
            indoor.Reverse(); float street=anchor.Y-level*2.8f;
            var points=new List<Vector3>{new(doorX+5,street,hallZ+4),new(doorX+3,street,hallZ),new(doorX,street,hallZ)};
            for(int step=0;step<level;step++) {points.Add(new(doorX-1,street+step*2.8f+1.4f,hallZ+.5f));points.Add(new(doorX,street+(step+1)*2.8f,hallZ));}
            points.AddRange(indoor); points.Add(anchor); _commutes[i]=points.ToArray();
        }
    }
    partial void UseSurveyCommutes(CampusRenderSnapshot s,ref bool used);
    private void PlaceStanders(IEnumerable<Vector3> points)
    {
        if (!_actors.Any(a=>!a.Seated && !a.Exiting)) return;
        using var source=points.GetEnumerator();
        var occupied=new List<Vector3>();
        foreach(var a in _actors) if(a.Seated) occupied.Add(a.Anchor);
        for(int i=0;i<_actors.Length;i++) {
            var a=_actors[i];
            if(a.Seated || a.Exiting) continue;
            while(source.MoveNext()) {
                Vector3 p=source.Current;
                if(occupied.Any(q=>Math.Abs(q.X-p.X)<.6f && Math.Abs(q.Z-p.Z)<.6f)) continue;
                occupied.Add(p); _actors[i]=a with { Anchor=p, Angle=(a.Seed%17-8)*.18f }; break;
            }
        }
    }

    // Scene rebuilds replace all render slots, but not an employee's progress.
    private readonly record struct JourneyKey(int Floor,bool Garage,bool Survey,int Id,string Desk,bool Exit);
    private Dictionary<JourneyKey,Journey> _journeyBook=new();
    internal void TakeJourneys(CampusView previous)
    {
        _journeyBook=previous._journeyBook;
        previous._journeyBook=new();
    }
    private static bool CrossesStudio(Rect2 box,Vector2 a,Vector2 b)
    {
        var c=box.Position; var d=box.End;
        var e=new Vector2(c.X,d.Y); var f=new Vector2(d.X,c.Y);
        return Geometry2D.SegmentIntersectsSegment(a,b,c,e).VariantType!=Variant.Type.Nil ||
            Geometry2D.SegmentIntersectsSegment(a,b,e,d).VariantType!=Variant.Type.Nil ||
            Geometry2D.SegmentIntersectsSegment(a,b,d,f).VariantType!=Variant.Type.Nil ||
            Geometry2D.SegmentIntersectsSegment(a,b,f,c).VariantType!=Variant.Type.Nil;
    }
    private void BindJourneys(CampusRenderSnapshot s,int exitStart)
    {
        if (!_refreshingDetail || _journeys.Length!=_actors.Length) BuildWorkplaceCommutes(s);
        else {
            // Same snapshot, only the mesh detail changed.
            for(int i=0;i<_actors.Length;i++) if(!_actors[i].Seated && !_actors[i].Exiting)
                _actors[i]=_actors[i] with { Anchor=_journeys[i].Stand, Angle=_journeys[i].Yaw };
            return;
        }
        // Survey, garage, exits and standers must obey the same exclusion, including a long single segment.
        if (s.Studios is { Modules.Length: > 0 }) {
            var inverse = StudioFloorPose(s).AffineInverse();
            Vector2 Local(Vector3 p) { var v = inverse * p; return new(v.X,v.Z); }
            var boxes = s.Studios.ReservedFootprints.Select(b => b.Grow(.18f)).ToArray();
            for (int i=0;i<_actors.Length;i++) {
                var actor = _actors[i];
                if (actor.Desk?.StartsWith("indoor-studio/",StringComparison.Ordinal)==true) continue;
                if (!actor.Exiting && boxes.Any(b => b.HasPoint(Local(actor.Anchor))))
                    _actors[i] = actor with { Anchor = HiddenActor };
                if (_commutes[i] is not {} path) continue;
                for (int j=1;j<path.Length;j++) {
                    var a = Local(path[j-1]); var b = Local(path[j]);
                    if (!boxes.Any(box => box.HasPoint(a) || box.HasPoint(b) || CrossesStudio(box,a,b))) continue;
                    _commutes[i]=null; break;
                }
            }
        }
        _journeys=new Journey[_actors.Length];
        if(s.Gallery) return;
        var active=new HashSet<JourneyKey>();
        for(int i=0;i<_actors.Length;i++) {
            var a=_actors[i];
            int id=a.Person?.Id ?? (a.Exiting ? exitStart-i-1 : -1-i);
            var key=new JourneyKey(s.Floor,s.StarterGarage,s.Survey!=null,id,a.Desk,a.Exiting);
            var path=a.Seated || a.Exiting ? _commutes[i] : null;
            if(!_journeyBook.TryGetValue(key,out var j) || (!a.Seated && !a.Exiting)) {
                j=new Journey(a,path,(a.Action==Activity.CarryBox ? (i-exitStart)*.48f : i*.13f));
                _journeyBook[key]=j;
            } else if(!j.Done && (path==null || !j.Points.SequenceEqual(path))) {
                // Never interpolate through newly blocked furniture or restart at the door.
                j.Done=true;
            }
            active.Add(key);
            _journeys[i]=j;
            if(j.Done) _commutes[i]=null;
        }
        foreach(var k in _journeyBook.Keys.Where(k=>k.Floor==s.Floor && k.Garage==s.StarterGarage &&
            k.Survey==(s.Survey!=null) && !active.Contains(k)).ToArray()) _journeyBook.Remove(k);
    }
}
