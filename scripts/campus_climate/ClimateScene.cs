using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

internal sealed record ClimateRoute(int Ordinal, string Kind, bool Outdoor, bool Central, Godot.Vector2? Target = null);
internal sealed record ClimateScene(bool Snow, bool Leaves, bool Coats, ClimateRoute[] Routes)
{
    internal static readonly ClimateScene Empty = new(false,false,false,[]);
}
public partial class GameManager
{
    partial void AddBuiltClimateRoutes(CampusFloor floor,List<ClimateRoute> routes);
    private ClimateScene ClimateAppearance(CampusFloor floor, string region)
    {
        if (!HasIndustryCampaign || !ThermalData.Regions.TryGetValue(region, out var zone)) return ClimateScene.Empty;
        var w = Weather(region,GameMonth);
        int day = Math.Clamp(BusinessDay - _calendar.Start(GameMonth),1,_calendar.MonthLength(GameMonth));
        int season = (GameMonth % 12 + (zone.South ? 6 : 0)) % 12 + 1;
        var routes = new List<ClimateRoute>();
        if (floor != null)
        {
            foreach (var a in HeatBook.Assets.Where(a => a.Retired == null && a.Building == floor.Building))
            {
                var item = ThermalData.Equipment[a.Item];
                int room = a.Room <= 1 ? -1 : floor.Rooms.FindIndex(r => r.ClimateRoomId == a.Room);
                if (room < 0 && a.Room != 0 && !(a.Room == 1 && floor.Id == 1)) continue;
                routes.Add(new(room,item.Route,item.Outdoor,a.Room == 0));
            }
        }
        if (floor != null) AddBuiltClimateRoutes(floor,routes);
        return new(w.Event == "snow" && day >= w.From && day <= w.Through, season >= HeatRules.LeafStart && season <= HeatRules.LeafEnd,
            w.At(day) < HeatRules.CoatBelow,routes.ToArray());
    }
    private void ForecastNotice(int day, int month)
    {
        // Invalidate the render frame only when a visible weather boundary changes.
        int date = day - _calendar.Start(month);
        if (HeatBook.Forecasts.TryGetValue(_campusRegion,out var shown) && shown[0].Event != "normal" &&
            (date + 1 == shown[0].From || date == shown[0].Through)) _campusDrawn = -1;
        if (IndustryHeadless) return;
        foreach (var region in Estate.Floors.Select(f => f.Region).Distinct().Order(StringComparer.Ordinal))
            foreach (var w in HeatBook.Forecasts[region])
            {
                if (w.Event == "normal" || _calendar.Start(w.Period) + w.From - HeatRules.Weather.LeadDays != day) continue;
                void Notify() => ShowToast(CampusRegionName(region),HF("forecast", H("weather." + w.Event),FormatStudioDate(w.Period,w.From-1),FormatStudioDate(w.Period,w.Through-1),w.Normal+w.Delta),DeskTeal);
                if (_closingMonth) PublishAfterMonth(Notify); else Notify();
            }
    }
}
internal partial class CampusView
{
    private void ShowClimateEquipment(CampusRenderSnapshot s)
    {
        int plant = 0;
        foreach (var route in s.Climate.Routes)
        {
            float x = 2.5f, z = 3.2f;
            if (route.Ordinal >= 0 && route.Ordinal < s.Rooms.Length)
            {
                var room = s.Rooms[route.Ordinal]; x = room.X + room.Width / 2f; z = room.Z + room.Depth / 2f;
            }
            if (route.Target is {} target) { x=target.X; z=target.Y; }
            if (route.Central)
            {
                float hx = 2.5f + plant++ * 1.8f;
                Bevel(hx,.75f,-1.25f,1.35f,1.45f,.9f,"627773");
                Disc(hx,1.53f,-1.25f,1,.13f,.71f,"43514e");
                Bevel(hx,.14f,-1.25f,1.42f,.23f,.96f,Iron);
                Box(hx,.81f,-1.72f,1.05f,.85f,.06f,"3f5858");
                if (_lod>0) for(int i=0;i<5;i++) Box(hx,.48f+i*.16f,-1.77f,.94f,.065f,.08f,"99aaa1");
                // Return plenum and insulated flow/return risers beside the air handler.
                Bevel(hx-.39f,1.92f,-1.17f,.46f,.72f,.48f,"9da99e");
                Box(hx-.39f,2.31f,-.48f,.46f,.25f,1.64f,"adb8ac");
                for(int j=0;j<2;j++) {
                    Disc(hx+.42f+j*.16f,1.09f,-1.62f,.105f,1.92f,.105f,j==0?"a67a59":"718f91");
                    Disc(hx+.42f+j*.16f,1.73f,-1.62f,.20f,.11f,.20f,Cream);
                }
                Disc(hx,1.63f,-1.25f,.63f,.07f,.56f,Iron);
                Beam(new(hx,.8f,-1.1f),new(hx,2.7f,-1.1f),.12f,.12f,"898e89");
                Beam(new(hx,2.7f,-1.1f),new(hx,2.7f,.4f),.12f,.12f,"898e89");
                foreach (var r in s.Rooms) Run(r.X+r.Width/2f,r.Z+r.Depth/2f,route.Kind,hx);
            }
            else Run(x,z,route.Kind,1.2f);
            if (route.Outdoor)
            {
                Bevel(x,1.3f,-.48f,.92f,.6f,.38f,"d2d5c9");
                Box(x,1.64f,-.49f,1.05f,.09f,.48f,"919d91");
                for(int side=-1;side<=1;side+=2) Box(x+side*.30f,.96f,-.47f,.10f,.12f,.45f,Iron);
                Piece(Form.Column,x+.14f,1.30f,-.685f,.50f,.075f,.50f,Iron,0,90);
                Piece(Form.Column,x+.14f,1.30f,-.73f,.14f,.045f,.14f,"abbab1",0,90);
                if(_lod>0) {
                    for(int i=0;i<3;i++) Piece(Form.Block,x+.14f,1.30f,-.727f,.41f,.055f,.025f,"8c9d93",0,0,i*60);
                    for(int i=0;i<4;i++)Box(x-.27f,1.15f+i*.10f,-.68f,.20f,.035f,.04f,"738780");
                }
            }
        }
        void Run(float x,float z,string kind,float trunk)
        {
            string color=kind switch { "water" => "ae806a", "cable" => "736a52", "refrigerant" => "82a7a1", _ => "9fa9a6" };
            float width=kind=="duct"?.16f:.055f;
            if (Math.Abs(x-trunk)>.01f) Beam(new(trunk,2.7f,.4f),new(x,2.7f,.4f),width,width,color);
            if (Math.Abs(z-.4f)>.01f) Beam(new(x,2.7f,.4f),new(x,2.7f,z),width,width,color);
            Box(x,2.65f,z,width*3,.10f,width*4,color);
        }
    }
    private void ShowClimateSnow(ClimateScene weather)
    {
        if (!weather.Snow) return;
        var snow = new CpuParticles3D { Name="CampusSnow", Amount=_lod==0?54:150, Lifetime=4, Preprocess=4, LocalCoords=true,
            Position=new(11,8,7), EmissionShape=CpuParticles3D.EmissionShapeEnum.Box, EmissionBoxExtents=new(18,.3f,12),
            Direction=Vector3.Down, Spread=21, InitialVelocityMin=1.6f, InitialVelocityMax=2.2f, Gravity=new(.45f,-1.3f,0),
            Mesh=new BoxMesh { Size=new(.069f,.035f,.069f) }, Emitting=true };
        _model.AddChild(snow);
    }
}
