using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

internal partial class CampusConstructionMap : Control
{
    internal CampusPoint Center=new(0,0); internal float ScaleM=6;
    internal Action<CampusPoint> Pick;
    internal CampusPoint[][] Lots=[];internal CampusTitle Title;internal CampusBuildPlan Plan;internal int Level,Room;
    internal List<CampusPoint> Path=[];internal CampusPoint? Cursor;
    internal bool ShowServices;
    internal CampusZone[] Zones=[];
    private Vector2 Screen(CampusPoint p)=>Size/2+new Vector2((float)(p.X-Center.X),(float)(p.Z-Center.Z))*ScaleM;
    private CampusPoint World(Vector2 p)=>new(Center.X+(p.X-Size.X/2)/ScaleM,Center.Z+(p.Y-Size.Y/2)/ScaleM);
    public override void _GuiInput(InputEvent e) {
        if(e is InputEventMouseButton b && b.Pressed) {
            if(b.ButtonIndex==MouseButton.Left){var p=World(b.Position);Pick?.Invoke(new(Math.Round(p.X*2)/2,Math.Round(p.Z*2)/2));}
            else if(b.ButtonIndex is MouseButton.WheelUp or MouseButton.WheelDown){var at=World(b.Position);ScaleM=Math.Clamp(ScaleM*(b.ButtonIndex==MouseButton.WheelUp?1.4f:1/1.4f),.005f,1000);var after=World(b.Position);Center=new(Center.X+at.X-after.X,Center.Z+at.Z-after.Z);}
            else return;QueueRedraw();AcceptEvent();
        } else if(e is InputEventMouseMotion m && (m.ButtonMask&(MouseButtonMask.Middle|MouseButtonMask.Right))!=0){Center=new(Center.X-m.Relative.X/ScaleM,Center.Z-m.Relative.Y/ScaleM);QueueRedraw();AcceptEvent();}
    }
    public override void _Draw() {
        DrawRect(new Rect2(Vector2.Zero,Size),new Color("1d3033"));
        void Ring(CampusPoint[] ring,Color fill,Color stroke) {if(ring.Length<3)return;var v=ring.Select(Screen).ToArray();DrawColoredPolygon(v,fill);DrawPolyline([..v,v[0]],stroke,1.4f,true);}
        var tint=new Color[] {new("38453a"),new("3e4b42"),new("354944"),new("384755"),new("3c4858")};
        for(int i=0;i<Zones.Length;i++) {
            var zone=Zones[i];
            Ring(zone.Boundary,tint[i%tint.Length],new Color("708983"));
            var start=zone.Boundary.Select(Screen).ToArray();
            float x=Math.Max(0,start.Min(p=>p.X)), y=Math.Max(0,start.Min(p=>p.Y));
            if(start.Max(p=>p.X)>x+20 && start.Max(p=>p.Y)>y+20 && x<Size.X-20 && y<Size.Y-20)
                DrawString(GetThemeDefaultFont(),new Vector2(x+10,y+18),Loc.Tr("campus_build.site."+zone.Location));
        }
        foreach(var lot in Lots)Ring(lot,new Color("425653"),new Color("81978d"));
        if(Title!=null)Ring(Title.Boundary,new Color("38634f"),new Color("9be4ae"));
        var floor=Plan?.Levels.Find(f=>f.Id==Level);
        if(floor!=null) {
            Ring(floor.Outline,new Color("afaa95"),Colors.White);
            foreach(var room in Plan.Spaces.Where(r=>r.Level==Level))Ring(room.Outline,new Color(room.Id==Room?"e4bc70":room.Kind=="corridor"?"b5bdad":"769c9b"),new Color("263c42"));
            foreach(var a in Plan.Awnings.Where(a=>a.Building==floor.Building))Ring(a.Outline,new Color("adb597"),Colors.Olive);
            foreach(var hole in Plan.Spaces.Where(r=>r.Level==Level).SelectMany(r=>r.Cutouts))Ring(hole,new Color("1d3033"),new Color("a4ac9e"));
            foreach(var hole in floor.Voids)Ring(hole,new Color("1d3033"),new Color("a4ac9e"));
            foreach(var opening in Plan.Openings) {
                var a=Plan.Spaces.Find(r=>r.Id==opening.From);var b=Plan.Spaces.Find(r=>r.Id==opening.To);
                if(a?.Level!=Level&&b?.Level!=Level)continue;var at=Screen(b?.Level==Level&&opening.Far.HasValue?opening.Far.Value:opening.At);
                if(opening.Kind=="skybridge" && opening.Far is {} far && far!=opening.At && double.IsFinite(opening.Width) && opening.Width>0)
                    Ring(CampusBoundary.BridgeDeck(opening.At,far,opening.Width),new Color("899894"),Colors.SteelBlue);
                DrawCircle(at,4,opening.To==0?Colors.LightGreen:Colors.SteelBlue);
                if(ShowServices)foreach(var room in new[]{a,b}.Where(r=>r?.Level==Level)){var mid=Screen(new(room.Outline.Average(p=>p.X),room.Outline.Average(p=>p.Z)));DrawDashedLine(mid,at,Colors.PaleGreen,1,4);}
            }
            if(ShowServices)foreach(var room in Plan.Spaces.Where(r=>r.Level==Level&&Plan.Terminals.Any(t=>t.Space==r.Id))) {
                var center=Screen(new(room.Outline.Average(p=>p.X),room.Outline.Average(p=>p.Z)));var host=Screen(floor.Outline[0]);DrawDashedLine(host,new(center.X,host.Y),Colors.LightSkyBlue,1,4);DrawDashedLine(new(center.X,host.Y),center,Colors.LightSkyBlue,1,4);
            }
            if(Title?.UnderStructuralWork(floor.Building)==true)foreach(var edge in CampusBoundary.Edges(floor.Outline)) {
                var a=Screen(edge.A);var b=Screen(edge.B);DrawDashedLine(a,b,new Color("ecad53"),3,7);var t=(a+b)/2;DrawCircle(t,3,Colors.Gold);DrawLine(t+Vector2.Down*3,t+Vector2.Down*9,Colors.Orange,3);
            }
        }
        if(Path.Count>1)DrawPolyline(Path.Select(Screen).ToArray(),Colors.Gold,2,true);
        foreach(var p in Path)DrawCircle(Screen(p),3,Colors.Gold);if(Cursor.HasValue)DrawArc(Screen(Cursor.Value),5,0,Mathf.Tau,20,Colors.White,1.5f);
    }
}
