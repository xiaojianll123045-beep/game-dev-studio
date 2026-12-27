using System;
using System.Collections.Generic;
using System.Linq;

internal static class CampusEgress
{
    internal static CampusOpening[] WalkingRoute(CampusTitle site,int roomId) {
        if(!site.Available)return [];
        var sealedRooms=site.SealedRooms();
        var rooms=site.Facts.Rooms.Where(s=>site.Usable(s) || s.Kind=="corridor" && !sealedRooms.Contains(s.Id)).Select(r=>r.Id).Append(0).ToHashSet();
        var graph=new Dictionary<int,List<(int To,CampusOpening Edge)>>();
        void Add(int a,int b,CampusOpening e){if(!graph.TryGetValue(a,out var list))graph[a]=list=[];list.Add((b,e));}
        foreach(var e in site.Layout.Openings.OrderBy(e=>e.Id))if(rooms.Contains(e.From)&&rooms.Contains(e.To)&&!e.Kind.StartsWith("G",StringComparison.Ordinal)) {
            Add(e.From,e.To,e);if(e.Kind!="E1")Add(e.To,e.From,e);
        }
        int start=site.Facts.HostLease?.LandingSpace??0;if(!rooms.Contains(start))return [];
        var prev=new Dictionary<int,(int From,CampusOpening Edge)>{[start]=default};var queue=new Queue<int>();queue.Enqueue(start);
        while(queue.TryDequeue(out int from)&&!prev.ContainsKey(roomId))if(graph.TryGetValue(from,out var next))foreach(var (to,e) in next)if(prev.TryAdd(to,(from,e)))queue.Enqueue(to);
        if(!prev.ContainsKey(roomId))return [];var route=new List<CampusOpening>();for(int n=roomId;n!=start;n=prev[n].From)route.Add(prev[n].Edge);route.Reverse();return route.ToArray();
    }
    // Reverse traversal from legal exits. Through-shafts have no landing on skipped floors.
    internal static HashSet<int> Reachable(CampusBuildFacts facts,IReadOnlySet<int> privateLevels,IReadOnlySet<int> sealedRooms) {
        var allowed=facts.Rooms.Where(r=>(!privateLevels.Contains(r.Level)||r.Kind=="corridor")&&!sealedRooms.Contains(r.Id)).Select(r=>r.Id).ToHashSet();
        var next=new Dictionary<int,List<int>>();void Add(int a,int b){if(!next.TryGetValue(a,out var list))next[a]=list=[];list.Add(b);}
        foreach(var e in facts.Edges) {
            if(!allowed.Contains(e.From)||(e.To!=0&&!allowed.Contains(e.To))||e.Kind.StartsWith("G",StringComparison.Ordinal))continue;
            Add(e.To,e.From);if(e.Kind!="E1")Add(e.From,e.To);
        }
        if(facts.HostLease is {} lease && allowed.Contains(lease.LandingSpace))Add(0,lease.LandingSpace);
        var queue=new Queue<int>();queue.Enqueue(0);var reached=new HashSet<int>{0};
        while(queue.TryDequeue(out int id))if(next.TryGetValue(id,out var list))foreach(var n in list)if(reached.Add(n))queue.Enqueue(n);
        return reached;
    }
}
