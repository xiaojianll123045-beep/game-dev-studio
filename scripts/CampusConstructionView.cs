using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

internal sealed record CampusSurveyView(CampusLevelPlan Level,CampusSpacePlan[] Spaces,CampusOpening[] Doors,CampusTerminal[] Terminals,CampusAwning[] Awnings,int Work)
{
    internal bool Garage {get;init;}
    internal bool SurveyCoordinates {get;init;}
    internal int[] Stages {get;init;}=[];
    internal CampusOpening[] PassingLifts {get;init;}=[];
    internal CampusInterior Interior {get;init;}
    internal CampusProp[] WorkDesks {get;init;}=[];
    internal Dictionary<string,Vector3[]> Commutes {get;init;}=new();
}
public partial class GameManager
{
    private CampusSurveyView SurveyView(CampusFloor floor) {
        if(floor?.TitleId is not >0)return null;
        var site=Estate.Sites().First(s=>s.Id==floor.TitleId);var level=site.Layout.Levels.First(s=>s.Id==floor.PlanLevel);
        var spaces=site.Layout.Spaces.Where(s=>s.Level==level.Id).ToArray();var ids=spaces.Select(s=>s.Id).ToHashSet();
        var landings = site.Layout.Spaces.ToDictionary(room => room.Id, room => room.Level);
        var storeys = site.Layout.Levels.ToDictionary(f => f.Id);
        bool PassesThrough(CampusOpening opening) {
            if (opening.ShaftId == 0 || opening.To == 0) return false;
            var first = storeys[landings[opening.From]];
            var last = storeys[landings[opening.To]];
            return first.Building == level.Building && level.Storey > Math.Min(first.Storey, last.Storey) && level.Storey < Math.Max(first.Storey, last.Storey);
        }
        var view = new CampusSurveyView(level,spaces,site.Layout.Openings.Where(e=>ids.Contains(e.From)||ids.Contains(e.To)).ToArray(),
            site.Layout.Terminals.Where(t=>ids.Contains(t.Space)).ToArray(),site.Layout.Awnings.Where(a=>a.Building==level.Building).ToArray(),site.UnderStructuralWork(level.Building)?site.Work:0) {
            Stages=site.StageLengths(BuildRules),
            PassingLifts = site.Layout.Openings.Where(PassesThrough).ToArray(),
            Interior = Industry.CampusInteriors.GetValueOrDefault(floor.Id)
        };
        return SurveyWorkDesks(site,view);
    }
}
internal partial class CampusView
{
    private void DrawSurvey(CampusSurveyView v) {
        var f=v.Level;var ring=f.Outline;double x0=ring.Min(p=>p.X),z0=ring.Min(p=>p.Z),width=ring.Max(p=>p.X)-x0,depth=ring.Max(p=>p.Z)-z0;
        float scale=v.Garage||v.SurveyCoordinates?1:(float)Math.Min(22/width,13/depth);
        Vector3 P(CampusPoint p,double h)=>v.SurveyCoordinates ? new((float)p.X,(float)h,(float)p.Z) : v.Garage
            ? new((float)(p.X-x0),(float)h,(float)(p.Z-z0))
            : new(12+(float)(p.X-x0-width/2)*scale,(float)h*scale,7+(float)(p.Z-z0-depth/2)*scale);
        var shafts = v.Doors.Concat(v.PassingLifts).Where(o => o.Kind != "skybridge" && !CampusConstructionProjection.In(o.Kind, CampusConstructionProjection.Doors))
            .DistinctBy(o => o.At).Select(o => (Opening: o, Shaft: GameManager.BuildRules.Lifts.FirstOrDefault(l => l.Id == o.Kind)?.ShaftM)).ToArray();
        var wells = shafts.Select(s => {
            double w = s.Shaft?[0] ?? 1, d = s.Shaft?[1] ?? 1;
            return CampusBoundary.Box(s.Opening.At.X-w/2, s.Opening.At.Z-d/2, w, d);
        }).ToArray();
        using var surface = new SurfaceTool();
        surface.Begin(Mesh.PrimitiveType.Triangles);
        // All level polygons share a surface. The paired crossings preserve concave outlines and holes.
        void Deck(CampusPoint[] outer, IEnumerable<CampusPoint[]> cuts, float y, string tint) {
            var loops = new[]{outer}.Concat(cuts).ToArray();
            var levels = loops.SelectMany(l => l).Select(p => p.Z).Distinct().Order().ToArray();
            var color = new Color(tint);
            var edges = loops.SelectMany(CampusBoundary.Edges).ToArray();
            static double AtZ((CampusPoint A, CampusPoint B) e, double z) => e.A.X+(e.B.X-e.A.X)*(z-e.A.Z)/(e.B.Z-e.A.Z);
            void Vertex((CampusPoint A, CampusPoint B) e, double z) {
                surface.SetColor(color); surface.SetNormal(Vector3.Up); surface.AddVertex(P(new(AtZ(e,z),z),y));
            }
            for (int i=1; i<levels.Length; i++) {
                double a=levels[i-1], b=levels[i], mid=(a+b)/2;
                var spans=edges.Where(e=>(e.A.Z>mid)!=(e.B.Z>mid)).OrderBy(e=>AtZ(e,mid)).ToArray();
                for (int j=1; j<spans.Length; j+=2) {
                    var left=spans[j-1]; var right=spans[j];
                    Vertex(left,a); Vertex(right,a); Vertex(right,b);
                    Vertex(left,a); Vertex(right,b); Vertex(left,b);
                }
            }
        }
        var months = v.Stages.Length==3?v.Stages:GameManager.BuildRules.StageMonths;
        bool foundation = v.Work > months[1]+months[2], framing = !foundation && v.Work > months[2];
        string wall = f.Wall switch { "brick"=>"b47760", "timber"=>"ae845b", "curtain"=>"53777c", "stone"=>"92968a", "precast"=>"b6b4a9", _=>"999d98" };
        float excavation=foundation ? -.58f : 0;
        Deck(ring,f.Voids.Concat(wells),excavation,foundation ? "69523f" : f.Structure=="terrace"?"698165":"878176");
        M06SlabEdge(ring,P,scale,foundation,f.Structure);
        if(foundation)M06Earthworks(ring,f.Voids.Concat(wells).ToArray(),P,scale);
        float Height(CampusPoint p) {
            // Section the two camera-facing elevations so desks along them remain visible.
            double dx=(p.X-x0)/width-.5,dz=(p.Z-z0)/depth-.5;
            return (float)Math.Clamp(f.Height,2.35,4.4)*(dx*.52+dz>.07?.43f:.91f);
        }
        var saved = _frame;
        // Draw each uninterrupted span in a metre-based local frame with X along the edge.
        var drawnEdges=CampusBoundary.Edges(ring).ToList();
        void WallSpan(CampusPoint a, CampusPoint b, IEnumerable<(CampusPoint At,double Width)> gaps, bool exterior) {
            Vector3 start=P(a,0), delta=P(b,0)-start;
            float length=delta.Length()/scale;
            if (length<=0) return;
            var axis=delta.Normalized();
            float Along(CampusPoint p) => (P(p,0)-start).Dot(axis)/scale;
            void Span(float left,float right) {
                if (right-left<.015f) return;
                var center=start+axis*((right+left)*.5f*scale);
                _frame=saved*At(center.X,0,center.Z,-Mathf.RadToDeg(Mathf.Atan2(axis.Z,axis.X)),scale);
                float span=right-left;
                if (exterior) {
                    M06Elevation=Height(new((a.X+b.X)/2,(a.Z+b.Z)/2));
                    M06Enclosure=v.Work<=0?1f:Math.Clamp(1-(v.Work-.5f)/Math.Max(1,months[2]),0f,1f);
                    SurveyFacade(f,span,wall,foundation,framing,v.Work>0);
                }
                else {
                    Box(0,.14f,0,span,.23f,.13f,wall);
                    Box(0,.27f,0,span,.04f,.15f,"ded4bd");
                }
            }
            var cuts=gaps.Where(g=>CampusBoundary.On(a,b,g.At)).Select(g=>(Left:Along(g.At)-(float)g.Width/2,Right:Along(g.At)+(float)g.Width/2)).ToList();
            if(!exterior) {
                // Exclude all portions already covered by the facade or an earlier room, including short spans.
                foreach(var edge in drawnEdges) {
                    float u=Along(edge.A),v=Along(edge.B);
                    if((P(edge.A,0)-start-axis*(u*scale)).Length()>.0001f*scale ||
                       (P(edge.B,0)-start-axis*(v*scale)).Length()>.0001f*scale)continue;
                    if(Math.Max(u,v)>0 && Math.Min(u,v)<length)cuts.Add((Math.Min(u,v),Math.Max(u,v)));
                }
                drawnEdges.Add((a,b));
            }
            float cursor=0;
            foreach(var cut in cuts.OrderBy(c=>c.Left)) {
                Span(cursor,Math.Min(length,cut.Left));cursor=Math.Max(cursor,cut.Right);
            }
            Span(cursor,length); _frame=saved;
        }
        var openings=v.Doors.Where(o=>CampusConstructionProjection.In(o.Kind,CampusConstructionProjection.Doors)).ToArray();
        var bridges=v.Doors.Where(o=>o.Kind=="skybridge" && o.Far.HasValue).ToArray();
        var landings=bridges.Select(o=>(At:v.Spaces.Any(r=>r.Id==o.From)?o.At:o.Far.Value, o.Width));
        var exits=openings.Where(o=>o.To==0).Select(o=>(o.At,o.Width)).Concat(landings).ToArray();
        foreach (var edge in CampusBoundary.Edges(ring)) WallSpan(edge.A,edge.B,exits.Concat((f.FittedWindows??[]).Select(w=>(w.At,1.2))),true);
        foreach(var pane in f.FittedWindows??[]) {
            var edge=CampusBoundary.Edges(ring).First(e=>CampusBoundary.On(e.A,e.B,pane.At));
            var at=P(pane.At,0); var axis=P(edge.B,0)-P(edge.A,0);
            _frame=saved*At(at.X,0,at.Z,-Mathf.RadToDeg(Mathf.Atan2(axis.Z,axis.X)),scale);
            M06Elevation=Height(new((edge.A.X+edge.B.X)/2,(edge.A.Z+edge.B.Z)/2));
            SurveyFacade(f with {Window=pane.Kind},1.2f,wall,foundation,framing,v.Work>0);
            if(foundation || framing) continue;
            Box(0,.46f,0,1.24f,.06f,.28f,Cedar); Box(0,.99f,0,1.24f,.07f,.28f,Cedar);
        }
        _frame=saved;
        if(!foundation && !framing) foreach(var door in openings.Where(o=>CampusBoundary.Rim(ring,o.At))) {
            var edge=CampusBoundary.Edges(ring).First(e=>CampusBoundary.On(e.A,e.B,door.At));
            var at=P(door.At,0);var delta=P(edge.B,0)-P(edge.A,0);
            _frame=saved*At(at.X,0,at.Z,-Mathf.RadToDeg(Mathf.Atan2(delta.Z,delta.X)),scale);
            float w=(float)door.Width;
            M06Door(door.Kind,w,Math.Min(2.15f,Height(door.At)));
        }
        _frame=saved;
        foreach (var room in (foundation || framing ? Array.Empty<CampusSpacePlan>() : v.Spaces)) {
            string floor=room.Color switch { "sage"=>"8caa90", "blue"=>"88a5bf", "grey"=>"929b9b", _=>room.Surface switch {"timber_floor"=>"c6ab81","tile"=>"d3cdbc","carpet"=>"ada997",_=>"c1bdaf"} };
            Deck(room.Outline,wells.Where(w=>CampusBoundary.Covers(room.Outline,w)).Concat(room.Cutouts),.025f,floor);
            M06FloorFinish(room,wells,P,scale);
            var gaps=openings.Where(o=>o.From==room.Id||o.To==room.Id).Select(o=>(o.At,o.Width))
                .Concat(bridges.Where(o=>o.From==room.Id||o.To==room.Id).Select(o=>(o.From==room.Id?o.At:o.Far.Value,o.Width))).ToArray();
            if(!v.Garage) foreach (var edge in CampusBoundary.Edges(room.Outline)) WallSpan(edge.A,edge.B,gaps,false);
        }
        var stops = v.Doors.Where(o => o.Kind != "skybridge" && !CampusConstructionProjection.In(o.Kind, CampusConstructionProjection.Doors)).Select(o => o.At).ToHashSet();
        foreach (var (op,shaft) in shafts) {
            if (foundation || !stops.Contains(op.At)) continue;
            var p=P(op.At,0); _frame=saved*At(p.X,p.Y,p.Z,0,scale);
            SurveyConnector(op.Kind,(float)(shaft?[0]??1),(float)(shaft?[1]??1));
        }
        foreach (var bridge in bridges) {
            var a=P(bridge.At,0); var b=P(bridge.Far.Value,0); var mid=(a+b)/2; var dir=b-a;
            _frame=saved*At(mid.X,0,mid.Z,-Mathf.RadToDeg(Mathf.Atan2(dir.Z,dir.X)),scale);
            float length=dir.Length()/scale, w=(float)bridge.Width;
            Box(0,-.09f,0,length,.18f,w,"8a9894");
            foreach (int side in new[]{-1,1}) {
                float z=side*w*.47f;
                Box(0,.58f,z,length,.065f,.055f,Iron);
                Piece(Form.Pane,0,.31f,z,length,.47f,.035f,"93b6bb");
                int bays=Math.Clamp((int)Math.Ceiling(length/2.4f),1,32);
                for(int i=0;i<=bays;i++) Box(length*((float)i/bays-.5f),.29f,z,.055f,.58f,.07f,Iron);
            }
        }
        foreach (var t in foundation || framing ? Array.Empty<CampusTerminal>() : v.Terminals) {
            var room=v.Spaces.First(r=>r.Id==t.Space);
            var loc=t.At??new CampusPoint(room.Outline.Average(p=>p.X),room.Outline.Average(p=>p.Z));
            if (!CampusBoundary.Inside(room.Outline,loc)||room.Cutouts.Any(h=>CampusBoundary.Inside(h,loc))) continue;
            var p=P(loc,.04); _frame=saved*At(p.X,p.Y,p.Z,t.Angle,scale);
            if(v.Garage) {
                if(t.Kind is "incandescent" or "fluorescent" or "cfl" or "led") {
                    float w=t.Kind=="fluorescent"?.76f:.25f;
                    Box(0,1.96f,0,w,.07f,.16f,Iron); Box(0,1.91f,0,w*.92f,.05f,.14f,t.Kind=="incandescent"?"ffe0a4":"ecf5de");
                } else {
                    _frame=saved*At(p.X,t.Kind=="extinguisher"?.6f:1.9f,p.Z,t.Angle,scale);
                    SurveyEquipment(t.Kind);
                }
            } else SurveyEquipment(t.Kind);
        }
        _frame=saved;
        foreach(var run in foundation || framing ? Array.Empty<CampusWallRun>() : f.Partitions??[]) {
            var a=P(run.A,0); var b=P(run.B,0); var center=(a+b)/2; float span=a.DistanceTo(b)/scale;
            float height=(float)Math.Min(f.Height,1.45);
            _frame=saved*At(center.X,0,center.Z,-Mathf.RadToDeg(Mathf.Atan2(b.Z-a.Z,b.X-a.X)),scale);
            string face=run.Kind switch {"brick"=>"bc8873","stone"=>"919991","timber"=>"bc9771","curtain"=>"80a6a2",_=>"aaa89e"};
            Box(0,height/2,0,span+.06f,height,.18f,face);
            Box(0,.08f,0,span+.07f,.15f,.20f,"5f7267");
            Box(0,height,0,span+.08f,.055f,.22f,"dbc9ab");
        }
        _frame=saved;
        if(!foundation && !framing && v.Interior is {} interior) {
            // CampusInterior uses the existing floor-view coordinates, including saved furniture poses.
            foreach(var prop in interior.Props.Concat(interior.MovedFurniture)) Furniture(prop);
            foreach(var partition in interior.Walls) {
                float dx=partition.EndX-partition.X,dz=partition.EndZ-partition.Z;
                Box((partition.X+partition.EndX)/2,partition.Height/2,(partition.Z+partition.EndZ)/2,
                    Mathf.Sqrt(dx*dx+dz*dz),partition.Height,.17f,wall,-Mathf.RadToDeg(Mathf.Atan2(dz,dx)));
            }
        }
        _frame=saved;
        foreach (var canopy in foundation || framing ? Array.Empty<CampusAwning>() : v.Awnings) {
            float height=(float)Math.Min(f.Height,2.8);
            Deck(canopy.Outline,[],height,"839f98");
            int ribs=Math.Clamp((int)((canopy.Outline.Max(p=>p.X)-canopy.Outline.Min(p=>p.X))/2.2),2,28);
            foreach(var rib in M06Runs(canopy.Outline,[],false,ribs)) {
                Beam(P(rib.A,height+.045),P(rib.B,height+.045),.11f*scale,.075f*scale,"d1c2a3");
                Beam(P(rib.A,height-.17),P(rib.B,height-.17),.09f*scale,.12f*scale,"738277");
            }
            foreach(var edge in CampusBoundary.Edges(canopy.Outline)) {
                var top=P(edge.A,height); var end=P(edge.B,height);
                Beam(top,end,.1f*scale,.1f*scale,Iron);
                Beam(top-Vector3.Up*.11f*scale,end-Vector3.Up*.11f*scale,.07f*scale,.09f*scale,Cedar);
                Beam(P(edge.A,0),top,.09f*scale,.09f*scale,"746f61");
                Beam(top-Vector3.Up*(.36f*scale),top.MoveToward(end,.44f*scale),.06f*scale,.06f*scale,Brass);
            }
        }
        _model.AddChild(new MeshInstance3D {Mesh=surface.Commit(),MaterialOverride=new StandardMaterial3D {
            VertexColorUseAsAlbedo=true,VertexColorIsSrgb=true,CullMode=BaseMaterial3D.CullModeEnum.Disabled }});
        PresetSignature(v, P);
    }
    private void SurveyFacade(CampusLevelPlan f,float length,string wall,bool foundation,bool framing,bool working)
    {
        if(!foundation && !framing){M06FinishedSpan(f,length,working,M06Elevation);return;}
        int count=Math.Clamp((int)Math.Ceiling(length/3.2f),1,32);
        float bay=length/count;
        for(int i=0;i<count;i++) {
            float x=(i+.5f)*bay-length/2;
            if(foundation){M06Foundation(x,bay);continue;}
            float h=(float)Math.Clamp(f.Height,2.4,4.1)*.88f;
            float left=x-bay*.46f;
            Box(left,.10f,0,.32f,.19f,.35f,"9f9d8e");
            Box(left,h*.5f,0,.105f,h,.22f,"596b6c");
            for(int side=-1;side<=1;side+=2)Box(left+side*.079f,h*.5f,0,.055f,h,.27f,"7e8d88");
            Box(x,h,0,bay,.19f,.25f,"556a6b");
            Beam(new(x-bay*.44f,.17f,0),new(x+bay*.44f,h-.10f,0),.066f,.095f,"a88854");
        }
    }

}
