using System;
using System.Linq;
using System.Collections.Generic;
using Godot;

public partial class GameManager
{
    // Legacy building IDs and surveyed titles have separate sequences. Negative IDs address surveyed titles.
    partial void AddConstructionWorkplaces(Dictionary<WorkplaceSeat,WorkplaceLocation> seats,Dictionary<int,string> sites) {
        if(!HasIndustryCampaign) return;
        foreach(var site in Estate.Sites().Where(s=>!s.StarterGarage).OrderBy(t=>t.Id)) {
            sites[-site.Id]=site.Region;
            foreach(var room in site.Facts.Rooms.Where(r=>r.Use=="Office" && site.Usable(r)).OrderBy(r=>r.Id)) {
                var where=new WorkplaceLocation(-site.Id,site.Region,site.Division,(int)Math.Floor(room.Area),room.Id,null);
                for(int n=1;n<=room.Capacity;n++) seats.Add(new(-site.Id,room.Id,n),where);
            }
        }
    }
    partial void ResolveWorkplaceCampus(CampusFloor floor,ref int campus) {if(floor.TitleId>0)campus=-floor.TitleId;}
    partial void ShowWorkplaceRoute(Container body,WorkplaceSeat seat) {
        if(seat.Floor>=0 || Estate.Sites().FirstOrDefault(s=>s.Id==-seat.Floor) is not {} site)return;
        var path=CampusEgress.WalkingRoute(site,seat.Room);
        if(path.Length==0)return;
        int current=site.Facts.HostLease?.LandingSpace??0;
        var stops=new List<string>();
        if(current==0) {
            stops.Add(Loc.Tr("workplace.route.campus_entrance"));
            stops.Add(Loc.Tr("workplace.route.road"));
        } else stops.Add(Loc.Tr("workplace.route.lease_entrance"));
        foreach(var edge in path) {
            current=edge.From==current?edge.To:edge.From;
            if(current==0) {stops.Add(Loc.Tr("workplace.route.road"));continue;}
            var room=site.Facts.Rooms.First(r=>r.Id==current);var floor=site.Facts.Floors.First(f=>f.Id==room.Level);
            string label=edge.To==0?Loc.Tr("workplace.route.building_entrance"):edge.Kind=="E1"?Loc.Tr("workplace.route.escalator"):BuildRules.Lifts.Any(l=>l.Id==edge.Kind)?Loc.Tr("workplace.route.lift"):CampusConstructionProjection.In(edge.Kind,CampusConstructionProjection.Stairs)?Loc.Tr("workplace.route.stairs"):Loc.Tr("workplace.route.passage");
            stops.Add(Loc.TrF("workplace.route.step",label,floor.Storey,room.Id));
        }
        stops.Add(Loc.TrF("workplace.route.seat",seat.Number));
        body.AddChild(WorkspaceUi.Text(string.Join(" → ",stops),14,StudioSurfaces.Ink));
    }
}
