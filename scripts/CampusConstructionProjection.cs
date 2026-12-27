using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

internal static class CampusConstructionProjection
{
    internal const string Doors="single_door double_door glass_door sliding revolving fire_door";
    internal const string Stairs="straight switchback spiral fire_stair ramp";
    internal const string Walls="timber brick block stone curtain precast", Glass="single double triple", Windows="casement full_height window_wall", Roofs="flat pitched skylight green_roof pv", Structures="slab garage podium tower atrium_void terrace", Surfaces="concrete tile timber_floor carpet", Ceilings="exposed suspended acoustic";
    internal static bool In(string key,string list) => list.Split(' ').Contains(key,StringComparer.Ordinal);
    static void Check(bool condition,string key,object target=null) {if(!condition) throw new CampusPlanError(key,Convert.ToString(target,CultureInfo.InvariantCulture));}
    private sealed record TerminalTierOverride(string Tech, double? Factor);
    private sealed record TerminalTierGroup(string[] Items, TerminalTierOverride[] Tiers);
    private static readonly Lazy<Dictionary<string, TerminalTierOverride[]>> TerminalTierGroups = new(() => {
        const string path = "res://assets/campus_equipment_tiers.json";
        if (!FileAccess.FileExists(path)) return new(StringComparer.Ordinal);
        var groups = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, TerminalTierGroup>>(
            FileAccess.GetFileAsString(path), CampusBuildRules.Json);
        if (groups == null) return new(StringComparer.Ordinal);
        return groups.Values.Where(group => group?.Items != null && group.Tiers != null)
            .SelectMany(group => group.Items.Select(item => (Item: item, group.Tiers)))
            .ToDictionary(pair => pair.Item, pair => pair.Tiers, StringComparer.Ordinal);
    });
    internal static CampusEquipmentTier TerminalTier(CampusBuildRules cfg, string kind, int tier)
    {
        if (tier < 0 || tier >= cfg.Tiers.Length) return null;
        var standard = cfg.Tiers[tier];
        if (!TerminalTierGroups.Value.TryGetValue(kind, out var overrides) || tier >= overrides.Length || overrides[tier] is not { } entry)
            return standard;
        return standard with { Tech = entry.Tech ?? standard.Tech, Factor = entry.Factor ?? standard.Factor };
    }
    internal static bool TerminalTierUnlocked(CampusEquipmentTier tier, Func<string,bool> tech) =>
        tier != null && (string.IsNullOrEmpty(tier.Tech) || tech(tier.Tech));

    internal static CampusBuildFacts Compile(CampusBuildPlan plan,CampusPoint[] boundary,CampusBuildRules cfg,CampusRules r,Func<string,bool> tech,
        out (int Storey, int Room)? missingEntrance, CampusBuildPlan installedPlan=null)
    {
        var floors=new List<CampusFloorFact>(); var rooms=new List<CampusSpaceFact>(); var parts=new List<CampusPart>();
        var rings=new Dictionary<int,CampusPoint[]>(); var holes=new Dictionary<int,CampusPoint[][]>(); var spaces=new Dictionary<int,CampusPoint[]>();
        var byLevel=new Dictionary<int,CampusLevelPlan>(); var bySpace=new Dictionary<int,CampusSpacePlan>();
        var roomCuts=new Dictionary<int,CampusPoint[][]>();
        var edges=new List<CampusEdgeFact>(); var reverse=new Dictionary<int,List<int>> { [0]=[] };
        missingEntrance=null;
        bool hasOneWayPassage=false;
        var systems=new Dictionary<int,SortedSet<string>>(); var wells=new Dictionary<int,List<CampusPoint[]>>();
        void Part(string key,string spec,double quantity,double rate,string life) { Check(double.IsFinite(quantity*rate)&&quantity>=0 && rate>=0,"price",key);parts.Add(new(key,spec,quantity,rate,life)); }
        foreach(var f in plan.Levels.OrderBy(f=>f.Id)) {
            Check(f.Id>0 && f.Building>0 && byLevel.TryAdd(f.Id,f) && double.IsFinite(f.Height) && f.Height>0,"floor",f.Id);
            Check(In(f.Wall,Walls)&&In(f.Glass,Glass)&&In(f.Window,Windows)&&In(f.Roof,Roofs)&&In(f.Structure,Structures),"material",f.Id);
            Check(f.Structure!="garage" || f.Storey<0,"floor",f.Id);
            var ring=CampusBoundary.Ring(f.Outline); var cuts=f.Voids.Select(CampusBoundary.Ring).ToArray();
            Check(CampusBoundary.Covers(boundary,ring) && cuts.All(c=>CampusBoundary.Covers(ring,c)) && !cuts.Where((c,i)=>cuts.Take(i).Any(p=>CampusBoundary.Overlap(p,c))).Any(),"boundary",f.Id);
            foreach(var old in floors.Where(o=>o.Storey==f.Storey)) Check(old.Building!=f.Building && !CampusBoundary.Overlap(rings[old.Id],ring),"overlap",f.Id);
            var windows = f.FittedWindows ?? [];
            var used = new HashSet<int>();
            foreach (var pane in windows) {
                Check(pane != null && pane.Id > 0 && used.Add(pane.Id) && In(pane.Kind,Windows),"material",f.Id);
                Check(CampusBoundary.Doorway(ring,ring,pane.At,1.2),"boundary",f.Id);
                bool Intersects(CampusPoint at,double width) => CampusBoundary.Edges(ring).Any(edge =>
                    CampusBoundary.On(edge.A,edge.B,at) && CampusBoundary.On(edge.A,edge.B,pane.At) &&
                    Math.Pow(at.X-pane.At.X,2)+Math.Pow(at.Z-pane.At.Z,2)<Math.Pow((width+1.2)/2,2)-1e-8);
                Check(!windows.Any(w=>w!=null && w.Id<pane.Id && Intersects(w.At,1.2)) &&
                    !plan.Openings.Any(o=>o.To==0 && plan.Spaces.Any(s=>s.Level==f.Id && s.Id==o.From) && Intersects(o.At,o.Width)),"overlap",pane.Id);
                Part($"f/{f.Id}/sash/{pane.Id}",pane.Kind,1.2,r.FitoutPerArea*cfg.Items[pane.Kind].Price,"fitout");
            }
            var partitions=f.Partitions??[];
            used.Clear();
            var boundaries=plan.Spaces.Where(s=>s.Level==f.Id).SelectMany(s=>CampusBoundary.Edges(s.Outline)).Concat(CampusBoundary.Edges(ring)).ToArray();
            foreach(var run in partitions) {
                Check(run!=null && used.Add(run.Id) && run.Id>0 && In(run.Kind,Walls),"material",f.Id);
                var a=run.A; var b=run.B; double length=CampusBoundary.Distance(a,b);
                Check(double.IsFinite(length) && length>=.49 && CampusBoundary.Covers(ring,[a,b]) && !cuts.Any(c=>CampusBoundary.Overlap(c,[a,b])||CampusBoundary.Inside(c,a)||CampusBoundary.Inside(c,b)),"boundary",f.Id);
                Check(!boundaries.Any(e=>CampusBoundary.WallConflict(a,b,e.A,e.B)) && !partitions.Any(w=>w.Id<run.Id && CampusBoundary.WallConflict(a,b,w.A,w.B)),"overlap",run.Id);
                foreach(var door in plan.Openings.Where(o=>plan.Spaces.Any(s=>s.Level==f.Id&&(s.Id==o.From||s.Id==o.To))))
                    Check(CampusBoundary.Distance(door.At,CampusBoundary.Nearest(a,b,door.At))>=door.Width/2+.1,"door",door.Id);
                Part($"f/{f.Id}/partition/{run.Id}",run.Kind,length*f.Height,r.FitoutPerArea*cfg.Items[run.Kind].Price,"fitout");
            }
            rings[f.Id]=ring; holes[f.Id]=cuts;
            double area=CampusBoundary.Area(ring)-cuts.Sum(CampusBoundary.Area);Check(area>0,"floor",f.Id);
            var lining=ThermalData.Rules;
            Check(double.IsFinite(f.InsulationMm) && f.InsulationMm>=0 && f.InsulationMm<=lining.InsulationMaxMm,"material",f.Id);
            double layer=1/(1+f.InsulationMm*lining.InsulationResistancePerMm);
            double exposure=cfg.Items[f.Wall].Thermal*cfg.Items[f.Glass].Thermal*cfg.Items[f.Roof].Thermal*layer;
            if(f.InsulationMm>0) Part($"f/{f.Id}/insulation","insulation",area*f.InsulationMm,lining.InsulationCostPerM2Mm,"shell");
            floors.Add(new(f.Id,f.Building,f.Storey,f.Height,area,f.Structure,f.Wall,f.Glass,f.Window,f.Roof,exposure,cfg.Items[f.Window].Light+cfg.Items[f.Roof].Light));
            Part($"f/{f.Id}",f.Structure,area,r.ShellPerArea*cfg.Items[f.Structure].Price*(f.Storey<0?1.3:1),"shell");
            foreach(string finish in new[]{f.Wall,f.Glass,f.Window,f.Roof}) Part($"f/{f.Id}/{(In(finish,Walls)?"wall":In(finish,Glass)?"glass":In(finish,Windows)?"window":"roof")}",finish,area*f.Height/3,r.FitoutPerArea*cfg.Items[finish].Price,"shell");
        }
        var seenAwnings=new HashSet<int>();
        foreach(var awning in plan.Awnings.OrderBy(a=>a.Id)) {
            var shade=CampusBoundary.Ring(awning.Outline);var block=floors.Where(f=>f.Building==awning.Building).ToArray();
            Check(awning.Id>0 && seenAwnings.Add(awning.Id)&&block.Length>0 && CampusBoundary.Covers(boundary,shade)&&block.Any(f=>CampusBoundary.Overlap(rings[f.Id],shade)||CampusBoundary.Edges(shade).Any(e=>CampusFootprint.Shared(e.A,e.B,rings[f.Id]).Any())),"awning",awning.Id);
            double area=CampusBoundary.Area(shade);Part($"awning/{awning.Id}","awning/"+awning.Building,area,r.FitoutPerArea,"fitout");
            foreach(var floor in block) {int index=floors.IndexOf(floor);floors[index]=floor with{Daylight=floor.Daylight*(1-Math.Min(.75,area/floor.Area)),Insulation=floor.Insulation*(1-Math.Min(.25,.25*area/floor.Area))};}
        }
        foreach(var building in floors.GroupBy(f=>f.Building)) {
            var ordered=building.OrderBy(f=>f.Storey).ToArray(); Check(plan.HostLease is {} lease ? ordered.Length==1 && ordered[0].Id==lease.Level && ordered[0].Storey>=0 && ordered[0].Storey<lease.HostStoreys : ordered.Any(f=>f.Storey==0) && (long)ordered[^1].Storey-ordered[0].Storey+1==ordered.Length,"floor",building.Key);
        }
        foreach(var s in plan.Spaces.OrderBy(s=>s.Id)) {
            Check(s.Id>0&&bySpace.TryAdd(s.Id,s)&&byLevel.ContainsKey(s.Level)&&cfg.Rooms.ContainsKey(s.Kind)&&s.Units>=0,"room",s.Id);
            Check(In(s.Surface,Surfaces)&&In(s.Ceiling,Ceilings),"material",s.Id);
            var required=CampusFacilityAccess.RequiredTechnology(s.Kind);Check(required==null || tech(required),"technology",s.Kind);
            var ring=CampusBoundary.Ring(s.Outline);
            var cuts=s.Cutouts.Select(CampusBoundary.Ring).ToArray();roomCuts[s.Id]=cuts;
            Check(cuts.All(c=>CampusBoundary.Covers(ring,c))&&!cuts.Where((c,i)=>cuts.Take(i).Any(p=>CampusBoundary.Overlap(c,p))).Any(),"boundary",s.Id);
            Check(CampusBoundary.Covers(rings[s.Level],ring)&&holes[s.Level].All(h=>!CampusBoundary.Overlap(h,ring)||cuts.Any(c=>CampusBoundary.Covers(c,h))),"boundary",s.Id);
            Check(!spaces.Any(p=>bySpace[p.Key].Level==s.Level && CampusBoundary.Overlap(p.Value,ring) && !cuts.Any(c=>CampusBoundary.Covers(c,p.Value)) && !roomCuts[p.Key].Any(c=>CampusBoundary.Covers(c,ring))),"overlap",s.Id);
            spaces[s.Id]=ring;reverse[s.Id]=[];systems[s.Id]=new(StringComparer.Ordinal); wells[s.Id]=[];
        }
        var terms=plan.Terminals.OrderBy(t=>t.Space).ThenBy(t=>t.Kind,StringComparer.Ordinal).ThenBy(t=>t.Tier).ToArray();
        var terminalKeys=new HashSet<(int,string,int)>();
        foreach(var t in terms) {
            Check(bySpace.ContainsKey(t.Space)&&cfg.Items.ContainsKey(t.Kind)&&!In(t.Kind,Doors+" "+Stairs+" "+Walls+" "+Glass+" "+Windows+" "+Roofs+" "+Structures+" "+Surfaces+" "+Ceilings+" skybridge")&&!cfg.Lifts.Any(l=>l.Id==t.Kind),"equipment",t.Kind);
            var grade = TerminalTier(cfg, t.Kind, t.Tier);
            Check(t.Count > 0 && grade != null && terminalKeys.Add((t.Space,t.Kind,t.Tier)), "equipment", t.Space);
            // An existing terminal can keep its grade even if the new catalog requires a different technology.
            bool retained = grade.Tech != cfg.Tiers[t.Tier].Tech &&
                installedPlan?.Terminals.Any(old => old.Space == t.Space && old.Kind == t.Kind &&
                old.Tier == t.Tier && old.At == t.At && old.Count >= t.Count) == true;
            Check(retained || TerminalTierUnlocked(grade, tech), "technology", t.Kind);
            if(t.At is {} endpoint)Check(CampusBoundary.Inside(spaces[t.Space],endpoint)&&!roomCuts[t.Space].Any(c=>CampusBoundary.Inside(c,endpoint)||CampusBoundary.Rim(c,endpoint)),"equipment",t.Space);
            systems[t.Space].Add(t.Kind);Part($"t/{t.Space}/{t.Kind}/{t.Tier}",t.Kind,t.Count,cfg.Items[t.Kind].Price*r.FitoutPerArea*grade.Factor,"equipment");
        }
        if(plan.HostLease is {} host) {
            Check(byLevel.Count==1 && bySpace.TryGetValue(host.LandingSpace,out var lobby)&&lobby.Level==host.Level && lobby.Kind=="corridor" && SharedExterior(spaces[lobby.Id],rings[lobby.Level]),"lease");
            reverse[0].Add(host.LandingSpace);
            reverse[host.LandingSpace].Add(0);
            parts.RemoveAll(p=>p.Life=="shell");
        }
        static bool SharedExterior(CampusPoint[] a,CampusPoint[] b)=>CampusBoundary.Edges(a).Any(e=>CampusFootprint.Shared(e.A,e.B,b).Any());
        var shaftParts=new HashSet<int>();var shafts=new Dictionary<int,(string Kind,int Building,CampusPoint At,SortedSet<int> Stops)>();
        var reservations=new Dictionary<(int Level,CampusPoint At),(int Shaft,string Kind)>();
        static double Elevation(CampusBuildPlan layout, CampusLevelPlan level) =>
            Math.Sign(level.Storey)*layout.Levels.Where(l=>l.Building==level.Building &&
                l.Storey>=Math.Min(0,level.Storey) && l.Storey<Math.Max(0,level.Storey)).OrderBy(l=>l.Storey).Sum(l=>l.Height);
        var openingIds=new HashSet<int>();
        foreach(var e in plan.Openings.OrderBy(e=>e.Id)) {
            Check(e.Id>0&&openingIds.Add(e.Id)&&bySpace.ContainsKey(e.From)&&e.From!=e.To&&(e.To==0||bySpace.ContainsKey(e.To)),"opening",e.Id);
            var a=bySpace[e.From];var f=byLevel[a.Level]; var b=e.To==0?null:bySpace[e.To]; var g=b==null?null:byLevel[b.Level];bool oneWay=false,people=true,bill=true;double quantity=1;
            Check(e.ShaftId>=0&&double.IsFinite(e.Width)&&e.Width>0,"opening",e.Id);
            if(In(e.Kind,Doors)) {
                Check(e.ShaftId==0,"opening",e.Id);
                Check(b==null?f.Storey==0:b.Level==a.Level,"door",e.Id);
                Check(new[]{spaces[a.Id]}.Concat(roomCuts[a.Id]).Any(face=>(b==null?new[]{rings[a.Level]}:new[]{spaces[b.Id]}.Concat(roomCuts[b.Id])).Any(target=>CampusBoundary.Doorway(face,target,e.At))),"door",e.Id);
                if(e.Kind=="fire_door") {systems[a.Id].Add(e.Kind);if(b!=null)systems[b.Id].Add(e.Kind);}
            } else if(e.Kind=="skybridge") {
                Check(e.ShaftId==0,"bridge",e.Id);
                Check(g!=null&&f.Building!=g.Building&&Math.Abs(Elevation(plan,f)-Elevation(plan,g))<.01&&e.Far.HasValue && CampusBoundary.Doorway(spaces[a.Id],rings[f.Id],e.At,e.Width)&&CampusBoundary.Doorway(spaces[b.Id],rings[g.Id],e.Far.Value,e.Width),"bridge",e.Id);
                var deck=CampusBoundary.BridgeDeck(e.At,e.Far.Value,e.Width);
                double dx=e.At.X-e.Far.Value.X,dz=e.At.Z-e.Far.Value.Z;quantity=Math.Sqrt(dx*dx+dz*dz)*e.Width;
                Check(CampusBoundary.Covers(boundary,deck)&&floors.Where(l=>l.Storey==f.Storey).All(l=>!CampusBoundary.Overlap(rings[l.Id],deck)),"bridge",e.Id);
            } else {
                var lift=cfg.Lifts.FirstOrDefault(l=>l.Id==e.Kind);Check(lift!=null||In(e.Kind,Stairs),"opening",e.Kind);
                Check(g!=null&&f.Building==g.Building&&(Math.Abs((long)f.Storey-g.Storey)==1 || lift!=null && !lift.OneWay && e.ShaftId>0 && f.Storey!=g.Storey),"alignment",e.Id);
                int low=Math.Min(f.Storey,g.Storey),high=Math.Max(f.Storey,g.Storey);
                var flight=floors.Where(l=>l.Building==f.Building && l.Storey>=low&&l.Storey<=high).OrderBy(l=>l.Storey).ToArray();
                double rise=flight.Take(flight.Length-1).Sum(l=>l.Height);
                if(e.ShaftId>0) {
                    if(!shafts.TryGetValue(e.ShaftId,out var shaftInfo))shafts[e.ShaftId]=shaftInfo=(e.Kind,f.Building,e.At,new());
                    Check(shaftInfo.Kind==e.Kind && shaftInfo.At==e.At && shaftInfo.Building==f.Building,"alignment",e.Id);
                    shaftInfo.Stops.Add(low);shaftInfo.Stops.Add(high);bill=shaftParts.Add(e.ShaftId);
                    if(lift!=null){double travel=floors.Where(l=>l.Building==f.Building && l.Storey>=shaftInfo.Stops.Min && l.Storey<shaftInfo.Stops.Max).Sum(l=>l.Height);
                        Check(shaftInfo.Stops.Count<=lift.MaxStops&&(lift.MaxTravelM==0||travel<=lift.MaxTravelM),"lift",e.Kind);}
                }
                if(lift!=null) {
                    Check((lift.MaxTravelM<=0||rise<=lift.MaxTravelM) && rise>=lift.MinRiseM && (lift.MaxRiseM<=0||rise<=lift.MaxRiseM),"lift",e.Kind);
                    oneWay=lift.OneWay;
                    people=!e.Kind.StartsWith("G",StringComparison.Ordinal);
                }
                double width=lift?.ShaftM?[0]??1, depth=lift?.ShaftM?[1]??1;
                var shaft=CampusBoundary.Box(e.At.X-width/2,e.At.Z-depth/2,width,depth);
                var ends=new List<int>{a.Id,b.Id};
                foreach(var pass in flight){var key=(pass.Id,e.At);if(reservations.TryGetValue(key,out var reserved))Check(reserved==(e.ShaftId,e.Kind),"alignment",e.Id);else reservations[key]=(e.ShaftId,e.Kind);
                    if(pass.Id==f.Id||pass.Id==g.Id)continue;
                    Check(CampusBoundary.Covers(rings[pass.Id],shaft)&&!holes[pass.Id].Any(h=>CampusBoundary.Overlap(h,shaft)),"alignment",e.Id);
                    foreach(var intersected in bySpace.Values.Where(x=>x.Level==pass.Id&&CampusBoundary.Overlap(spaces[x.Id],shaft)&&!roomCuts[x.Id].Any(c=>CampusBoundary.Covers(c,shaft))))ends.Add(intersected.Id);
                }
                foreach(int end in ends) {Check(CampusBoundary.Covers(spaces[end],shaft)&&!roomCuts[end].Any(c=>CampusBoundary.Overlap(c,shaft)),"alignment",e.Id);
                    if(wells[end].Any(p=>p.SequenceEqual(shaft)))continue;
                    Check(!wells[end].Any(p=>CampusBoundary.Overlap(p,shaft)),"alignment",e.Id);wells[end].Add(shaft);}
            }
            if(people) {
                reverse[e.To].Add(e.From);
                if(oneWay)hasOneWayPassage=true;
                else reverse[e.From].Add(e.To);
            }
            edges.Add(new(e.Id,e.From,e.To,e.Kind){Width=e.Width,ShaftId=e.ShaftId});if(bill)Part(e.ShaftId>0?$"shaft/{e.ShaftId}":$"e/{e.Id}",e.Kind,quantity,cfg.Items[e.Kind].Price*r.FitoutPerArea,"equipment");
        }
        CampusLiftInstallation.ValidatePlan(plan, cfg, tech, installedPlan);
        static HashSet<int> ReachableFromOutside(Dictionary<int,List<int>> graph) {
            var reached=new HashSet<int>{0};
            var queue=new Queue<int>();
            queue.Enqueue(0);
            while(queue.TryDequeue(out var node))
                foreach(var peer in graph[node])if(reached.Add(peer))queue.Enqueue(peer);
            return reached;
        }
        var exits=ReachableFromOutside(reverse);
        var entrances=exits;
        if(hasOneWayPassage) {
            var forward=reverse.Keys.ToDictionary(id=>id,_=>new List<int>());
            foreach(var (to,fromRooms) in reverse)
                foreach(int from in fromRooms)forward[from].Add(to);
            entrances=ReachableFromOutside(forward);
        }
        foreach(var s in bySpace.Values) {
            var type=cfg.Rooms[s.Kind];
            if(type.Staffed && byLevel[s.Level].Partitions is { Length: >0 } walls) {
                // Check every connected piece of the room after subtracting the physical partitions.
                // Keep the regional origin out of the float-based polygon clipper.
                var origin=s.Outline[0];
                Godot.Vector2 Local(CampusPoint p)=>new((float)(p.X-origin.X),(float)(p.Z-origin.Z));
                var pieces=new List<Godot.Vector2[]> { spaces[s.Id].Select(Local).ToArray() };
                foreach(var run in walls){var a=Local(run.A);var b=Local(run.B);var axis=(b-a).Normalized();var n=axis.Orthogonal()*.09f;
                    a-=axis*.09f;b+=axis*.09f;
                    Godot.Vector2[] barrier=[a+n,b+n,b-n,a-n];
                    pieces=pieces.SelectMany(face=>Godot.Geometry2D.ClipPolygons(face,barrier)).Where(face=>!Godot.Geometry2D.IsPolygonClockwise(face)).ToList();
                }
                if(pieces.Count!=1){var gates=plan.Openings.Where(o=>o.From==s.Id||o.To==s.Id).Select(o=>Local(o.Far.HasValue&&o.To==s.Id?o.Far.Value:o.At)).ToArray();
                    Check(pieces.Count>0 && pieces.All(face=>gates.Any(g=>Godot.Geometry2D.IsPointInPolygon(g,face)||Enumerable.Range(0,face.Length).Any(i=>Godot.Geometry2D.GetClosestPointToSegment(g,face[i],face[(i+1)%face.Length]).DistanceTo(g)<.02f))),"egress",s.Id);
                }
            }
            double area=CampusBoundary.Area(spaces[s.Id])-roomCuts[s.Id].Sum(CampusBoundary.Area)-wells[s.Id].Sum(CampusBoundary.Area);
            Check(area>=type.Minimum,"area",s.Id);Check(!type.Staffed || exits.Contains(s.Id),"egress",$"{byLevel[s.Level].Storey+1}F / #{s.Id}");
            if(type.Staffed && !entrances.Contains(s.Id))missingEntrance??=(byLevel[s.Level].Storey,s.Id);
            double per=type.Use switch {"Office"=>r.SeatArea,"Lab"=>r.LabArea,"Amenity"=>r.AmenityArea,_=>1};
            int capacity=(int)Math.Min(Math.Min(s.Units,type.Limit),Math.Floor(area/per));
            var devices=terms.Where(t=>t.Space==s.Id).ToArray();
            double upkeep=area*type.Monthly+devices.Sum(t=>t.Count*cfg.Items[t.Kind].Monthly*TerminalTier(cfg, t.Kind, t.Tier).Factor);
            // Keep the historical comfort projection stable for saved plans. Room-level morale uses actual fixture coverage.
            double light=devices.Select(t=>cfg.Items[t.Kind].Light).DefaultIfEmpty().Max();
            double network=devices.Sum(t=>cfg.Items[t.Kind].Network*t.Count*TerminalTier(cfg, t.Kind, t.Tier).Factor);
            rooms.Add(new(s.Id,s.Level,s.Kind,type.Use,area,capacity,s.Surface,s.Ceiling,upkeep,type.Effect*(1+light+floors.First(f=>f.Id==s.Level).Daylight*.1),type.Staffed,[..systems[s.Id]],network));
            if(s.Kind=="heritage")Part($"r/{s.Id}/heritage",s.Kind,1,r.LandmarkCost,"shell");
            Part($"r/{s.Id}",s.Kind,area,r.FitoutPerArea*type.Price,"fitout");Part($"r/{s.Id}/units",s.Kind,capacity,type.Use=="Lab"?r.LabEquipment:r.FitoutPerArea,"equipment");
            Part($"r/{s.Id}/surface",s.Surface,area,cfg.Items[s.Surface].Price*r.FitoutPerArea,"fitout");Part($"r/{s.Id}/ceiling",s.Ceiling,area,cfg.Items[s.Ceiling].Price*r.FitoutPerArea,"fitout");
        }
        return new([..floors],[..rooms],[..edges],terms.Select(t=>t with{At=null}).ToArray(),[..parts.OrderBy(p=>p.Key,StringComparer.Ordinal)]){HostLease=plan.HostLease};
    }
}
