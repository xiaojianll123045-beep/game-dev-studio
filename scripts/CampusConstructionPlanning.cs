using System;
using System.Collections.Generic;
using System.Linq;

public partial class GameManager
{
    private void RecordConstructionLand(CampusTitle site) {
        if(site.Layout.HostLease==null && !site.Sold && site.Land>0 && !site.LandRecorded){PostConstructionFactor(site,"land",CampusBoundary.Area(site.Boundary),site.Land);site.LandRecorded=true;}
    }
    private void SyncConstructionFloors(CampusTitle site) {
        if(site.Work==0)foreach(var key in site.Assets.Where(a=>a.Value.Commissioned==null).Select(a=>a.Key).ToArray())site.Assets[key]=site.Assets[key] with{Commissioned=GameMonth};
        site.RefreshAccess();
        RecordConstructionLand(site);
        // ID 1 remains the sole source of office seats and furniture.
        if(site.StarterGarage)return;
        var existing=Estate.Floors.Where(f=>f.TitleId==site.Id).ToDictionary(f=>f.PlanLevel);
        var oldIds=existing.Values.Select(f=>f.Id).ToHashSet();
        Estate.Bridges.RemoveAll(b=>oldIds.Contains(b.From)||oldIds.Contains(b.To));
        var live=site.Sold?Array.Empty<CampusFloorFact>():site.Facts.Floors;
        foreach(var (key,f) in existing.Where(p=>live.All(l=>l.Id!=p.Key)).ToArray()) {
            if(Estate.HeritageFloor==f.Id)Estate.HeritageFloor=0;
            Estate.Floors.Remove(f);existing.Remove(key);
        }
        foreach(var block in live.GroupBy(f=>f.Building)) {
            var baseFloor=block.FirstOrDefault(l=>l.Storey==0)??block.First();
            foreach(var l in block.OrderBy(l=>l.Id==baseFloor.Id?0:1).ThenBy(l=>l.Id)) {
                if(!existing.TryGetValue(l.Id,out var floor)) {
                    floor=new(){Id=Estate.NextId++,Opened=GameMonth,Region=site.Region,TitleId=site.Id,PlanLevel=l.Id,Tier=(CampusTier)site.Tier};
                    Estate.Floors.Add(floor);existing.Add(l.Id,floor);
                }
                floor.Transferred=site.SoldLevels.Contains(l.Id);floor.Subtenant=site.Facts.HostLease!=null;floor.BuildingId=existing[baseFloor.Id].Id;floor.Division=site.Division;
                bool ready=site.Facts.Rooms.Any(r=>r.Level==l.Id&&r.Use is ("Office" or "Lab")&&r.Capacity>0&&site.Usable(r));
                floor.QualifiedSince=ready?(floor.QualifiedSince??GameMonth):null;
            }
        }
        if(site.Available && site.Facts.Rooms.FirstOrDefault(r=>r.Kind=="heritage"&&site.Usable(r)) is {} museum && Estate.HeritageFloor==0){
            Estate.HeritageFloor=existing[museum.Level].Id;RecordIndustryMilestone("campus.garage","campus.heritage");}
        if(oldIds.Contains(Estate.HeritageFloor) && !site.Facts.Rooms.Any(r=>r.Kind=="heritage") && Estate.Floors.All(f=>f.Id!=Estate.HeritageFloor || f.HeritageCost==0))Estate.HeritageFloor=0;
        Estate.RestoreParcels();
        if(site.Available)foreach(var e in site.Facts.Edges.Where(x=>x.Kind=="skybridge")) {
            int Floor(int room)=>existing[site.Facts.Rooms.First(r=>r.Id==room).Level].Id;
            int a=Floor(e.From),b=Floor(e.To);var bridge=new CampusBridge(Math.Min(a,b),Math.Max(a,b));if(!Estate.Bridges.Contains(bridge))Estate.Bridges.Add(bridge);
        }
        Estate.GeometryChanged();
    }
    internal static CampusPoint? SharedDoor(CampusPoint[] a,CampusPoint[] b) {
        foreach(var e in CampusBoundary.Edges(a))foreach(var span in CampusFootprint.Shared(e.A,e.B,b)) {
            double dx=e.B.X-e.A.X,dz=e.B.Z-e.A.Z,t=(span.From+span.To)/(2*Math.Sqrt(dx*dx+dz*dz));return new(e.A.X+t*dx,e.A.Z+t*dz);
        }
        return null;
    }
    internal static void AddAutomaticDoors(CampusBuildPlan draft,CampusSpacePlan s) {
        var f=draft.Levels.First(l=>l.Id==s.Level);
        if(f.Storey==0 && SharedDoor(s.Outline,f.Outline) is {} at)draft.Openings.Add(new(draft.NextOpening,s.Id,0,"single_door",at));
        foreach(var other in draft.Spaces.Where(r=>r.Id!=s.Id && r.Level==s.Level))
            if(SharedDoor(s.Outline,other.Outline) is {} door) draft.Openings.Add(new(draft.NextOpening,s.Id,other.Id,"single_door",door));
    }
    private static CampusPoint? FindLanding(CampusPoint[] ring, Func<CampusPoint[],bool> clear) {
        double x0=ring.Min(p=>p.X),z0=ring.Min(p=>p.Z),w=ring.Max(p=>p.X)-x0,d=ring.Max(p=>p.Z)-z0;
        foreach(int n in new[]{1,3,9,27})for(int x=0;x<n;x++)for(int z=0;z<n;z++) {
            double a=x0+(x+.5)*w/n,b=z0+(z+.5)*d/n;
            var shaft=CampusBoundary.Box(a-.5,b-.5,1,1);
            if(CampusBoundary.Covers(ring,shaft) && clear(shaft))return new(a,b);
        }
        return null;
    }
    internal static CampusSpacePlan FillConstructionRoom(CampusBuildPlan plan,CampusLevelPlan level,CampusPoint[] ring,string kind,int units) {
        var room=new CampusSpacePlan(plan.NextSpace,level.Id,kind,CampusBoundary.Ring(ring),units);plan.Spaces.Add(room);AddAutomaticDoors(plan,room);return room;
    }
    private void ExtendManagedBuilding(CampusTitle s,CampusBuildPlan draft) {
        if(s.Layout.HostLease!=null||s.LetLevels.Count>0)return;
        var lower=draft.Levels.OrderByDescending(f=>f.Storey).ThenBy(f=>f.Id).FirstOrDefault();
        var level = lower ?? new CampusLevelPlan(draft.NextLevel, 1, 0, 3, s.Boundary);
        CampusSpacePlan oldHall = null;
        if (lower != null)
        {
            oldHall = draft.Spaces.FirstOrDefault(r => r.Level == lower.Id && r.Kind == "corridor");
            if (oldHall != null) level = lower with { Id = draft.NextLevel, Storey = lower.Storey + 1 };
            else if (draft.Spaces.Any(r => r.Level == lower.Id)) return;
        }
        // Keep the atrium open on the new floor. Choose a partition that leaves each void wholly in one room.
        var ring=CampusBoundary.Ring(level.Outline);
        var voids=level.Voids.Select(CampusBoundary.Ring).ToArray();
        foreach(bool xAxis in new[]{false,true}) {
            double Axis(CampusPoint p)=>xAxis?p.X:p.Z;
            double min=ring.Min(Axis),max=ring.Max(Axis);
            var ranges=voids.Select(v=>(Min:v.Min(Axis),Max:v.Max(Axis))).ToArray();
            var breaks=ranges.SelectMany(v=>new[]{v.Min,v.Max}).Append(min).Append(max).Distinct().Order().ToArray();
            var cuts=new[]{.25,.75,.5}.Select(f=>min+(max-min)*f)
                .Concat(breaks.Zip(breaks.Skip(1),(a,b)=>(a+b)/2)).Distinct();
            foreach(double cut in cuts) {
                if(ranges.Any(v=>cut>=v.Min && cut<=v.Max))continue;
                CampusPoint[] Clip(bool less) {
                    var pts=new List<CampusPoint>();
                    foreach(var (a,b) in CampusBoundary.Edges(ring)) {
                        double u=Axis(a)-cut,v=Axis(b)-cut;
                        if(less?u<=0:u>=0)pts.Add(a);
                        if(u*v<0) {
                            double t=u/(u-v);
                            pts.Add(new(a.X+t*(b.X-a.X),a.Z+t*(b.Z-a.Z)));
                        }
                    }
                    return CampusBoundary.Ring(pts.ToArray());
                }
                CampusPoint[] hall,office;
                try { hall=Clip(true); office=Clip(false); }
                catch(CampusPlanError) { continue; }
                var hallVoids=voids.Where(v=>v.Max(Axis)<cut).ToArray();
                var officeVoids=voids.Where(v=>v.Min(Axis)>cut).ToArray();
                if(SharedDoor(hall,office)==null || !CampusBoundary.Covers(ring,office) || !CampusBoundary.Covers(ring,hall) ||
                    hallVoids.Any(v=>!CampusBoundary.Covers(hall,v)) || officeVoids.Any(v=>!CampusBoundary.Covers(office,v)) ||
                    CampusBoundary.Area(office)-officeVoids.Sum(CampusBoundary.Area)<BuildRules.Rooms["open_studio"].Minimum)continue;
                var landing=FindLanding(hall, shaft=>!hallVoids.Any(v=>CampusBoundary.Overlap(v,shaft)) &&
                    (oldHall==null || CampusBoundary.Covers(oldHall.Outline,shaft) &&
                        !oldHall.Cutouts.Concat(lower.Voids).Any(v=>CampusBoundary.Overlap(v,shaft))));
                if(landing==null || CampusBoundary.Area(hall)-hallVoids.Sum(CampusBoundary.Area)-(oldHall==null?0:1)<BuildRules.Rooms["corridor"].Minimum)continue;
                if(!draft.Levels.Contains(level))draft.Levels.Add(level);
                CampusSpacePlan AddRoom(CampusPoint[] outline,string kind,int units,CampusPoint[][] cutouts) {
                    var room=new CampusSpacePlan(draft.NextSpace,level.Id,kind,outline,units){Cutouts=cutouts};
                    draft.Spaces.Add(room);
                    AddAutomaticDoors(draft,room);
                    return room;
                }
                var lobby=AddRoom(hall,"corridor",0,hallVoids);
                var room=AddRoom(office,"open_studio",BuildRules.Rooms["open_studio"].Limit,officeVoids);
                if(oldHall!=null)draft.Openings.Add(new(draft.NextOpening,lobby.Id,oldHall.Id,"straight",landing.Value));
                // These openings were just generated for this room. Installed openings are never rewritten by expansion.
                if(s.Management.Fire)MakeSafe(draft,room.Id,BuildRules.Requirements(IndustryYear,s.Location),replaceDoor: true);
                return;
            }
        }
    }
    internal void ImportLegacyConstruction(CampusBuildPlan draft,CampusBlueprint bp,CampusPoint origin,CampusLevelPlan target) {
        if(!BlueprintSchema(bp,out var layouts))throw new CampusPlanError("blueprint");
        int building=draft.Levels.Select(f=>f.Building).DefaultIfEmpty().Max()+1;CampusSpacePlan lower=null;
        for(int i=0;i<layouts.Length;i++) {
            var legacy=layouts[i];var level=bp.Scope=="WHOLE_BUILDING" || target==null?new CampusLevelPlan(draft.NextLevel,building,i,3,CampusBoundary.Box(origin.X,origin.Z,CR.FloorWidth,CR.FloorDepth)):target;
            if(!draft.Levels.Contains(level))draft.Levels.Add(level);
            CampusPoint[] Shift(CampusRoom r)=>CampusFootprint.Boundary(r).Select(p=>new CampusPoint(p.X+origin.X,p.Z+origin.Z)).ToArray();
            if(bp.Scope!="SINGLE_ROOM") {
                var corridor=FillConstructionRoom(draft,level,CampusBoundary.Box(origin.X,origin.Z+CR.RoomDepth,CR.FloorWidth,CR.FloorDepth-2*CR.RoomDepth),"corridor",0);
                if(lower!=null)draft.Openings.Add(new(draft.NextOpening,corridor.Id,lower.Id,"straight",new(origin.X+1,origin.Z+CR.FloorDepth*.5)));lower=corridor;
                foreach(var c in legacy.Corridors??[])FillConstructionRoom(draft,level,Shift(c.Shape),"corridor",0);
            }
            foreach(var room in legacy.Rooms) FillConstructionRoom(draft,level,Shift(room),room.FacilityId??room.Use switch{CampusUse.Office=>"open_studio",CampusUse.Lab=>"scope_lab",CampusUse.Collaboration=>"war_room",_=>"canteen"},room.Capacity(CR));
        }
    }
}
