using Godot;
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

public partial class M09Probe : Node
{
    private CampusView view;
    private string folder, prefix;
    private async Task Frame() => await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
    public override async void _Ready()
    {
        GetTree().CreateTimer(150).Timeout += () => GetTree().Quit(2);
        try {
            DisplayServer.WindowSetVsyncMode(DisplayServer.VSyncMode.Disabled);
            Engine.MaxFps = 0;
            folder = Path.GetFullPath(Path.Combine(ProjectSettings.GlobalizePath("res://"), "../../reports/M09/截图"));
            prefix = OS.GetCmdlineUserArgs().FirstOrDefault() ?? "前";
            view = new CampusView { Size = new(1280,720) }; AddChild(view);
            var desks = new CampusProp[]{new("Office/1/0",10,8,180),new("Office/1/1",12,8,180)};
            var site = new CampusRenderSnapshot(2018,2012,[new(4,28,"A",desks[0].Kind),new(11,59,"B",desks[1].Kind,22)],false,10,2,false,false,false,false,false,false,false,0,[],desks,[],[],"glass",[],false,[],false,false,[new(2012,2){Region="EA"}],1){ExpansionPurchased=true,Leaving=2,SeniorShare=.35};
            view.Present(site); view.SetProcess(false);
            async Task Shot(string name,float size,Vector3 target,float yaw=.36f) {
                view.M09Shot(size,target,yaw); await Frame(); await Frame();
                using var image=view.M09Image(); if(image.SavePng(Path.Combine(folder,prefix+"-"+name+".png"))!=Error.Ok) throw new IOException(name);
            }
            if(prefix=="性能") {
                foreach(int count in new[]{150,300}) {
                    GlobalSettings.CampusQuality=count==300?2:1;
                    view.M09Shot(11,new(4,0,16),.36f);view.Present(site with {Staff=count});view.M09Shot(26,new(10,0,6),.36f);view.SetProcess(true);
                    for(int i=0;i<240;i++)await Frame(); var windows=new double[5];
                    for(int j=0;j<5;j++){var clock=System.Diagnostics.Stopwatch.StartNew();for(int i=0;i<180;i++)await Frame();windows[j]=180/clock.Elapsed.TotalSeconds;}
                    GD.Print($"M09 HEAVY {count} {string.Join(",",windows.Select(x=>x.ToString("F2")))} instances={view.M09Count()}");view.SetProcess(false);
                }
                GetTree().Quit();return;
            }
            foreach(var (id,age,seniority) in new[]{(2,42,8),(16,24,2),(50,30,3),(84,58,22),(118,33,5)}) {
                var portrait=site with {Named=[new(id,age,"",null,seniority)],Staff=1,Leaving=0,Furniture=[]};
                view.M09Default(portrait);view.M09Shot(2,Vector3.Zero,0);
                var (point,yaw)=view.M09Portrait();await Shot($"人物-{id}",1.85f,point,yaw);
            }
            view.M09Default(site);
            await Shot("总览",35,new(10,0,5)); await Shot("街口",8,new(6,0,17)); await Shot("站台",7,new(18,0,16)); await Shot("停车庭院",11,new(-10,0,7)); await Shot("花池",6,new(9,0,-3.7f),3.3f); await Shot("员工",4,new(11,1,7),3.3f);
            view.Present(site with {Year=1986,BuiltYear=1980,Blocks=[new(1980,2){Region="EU"}]}); await Shot("旧街",11,new(4,0,16));
            foreach(string region in new[]{"NA","EU","EA","EM","AU"}) foreach(int year in new[]{1976,1996,2016}) {
                var district=site with { Year=year,BuiltYear=year,Blocks=[new(year,2){Region=region}], Staff=24 };
                view.M09Default(district); await Frame(); await Frame();
                using var overview=view.M09Image(); if(overview.SavePng(Path.Combine(folder,$"{prefix}-默认-{region}-{year}.png"))!=Error.Ok) throw new IOException(region);
                if(region=="NA") await Shot($"车位-{year}",8,new(-11,0,8.5f),1.02f);
            }
            view.M09Shot(11,new(4,0,16),.36f); view.Present(site with {Staff=150}); view.M09Shot(26,new(10,0,6),.36f); view.SetProcess(true);
            for(int i=0;i<120;i++) await Frame(); var samples=new double[5]; for(int j=0;j<5;j++){var timer=System.Diagnostics.Stopwatch.StartNew();for(int i=0;i<100;i++)await Frame();samples[j]=100/timer.Elapsed.TotalSeconds;}
            GD.Print($"M09 PERF {string.Join(",",samples.Select(x=>x.ToString("F2")))} instances={view.M09Count()} size={view.Size}"); GetTree().Quit();
        } catch(Exception ex){GD.PushError(ex.ToString());GetTree().Quit(1);}
    }
}
internal partial class CampusView
{
    internal void M09Shot(float size, Vector3 target,float yaw){_zoom=_targetZoom=size; _pan=_targetPan=Vector3.Zero; _yaw=yaw; PlaceCamera(); _camera.HOffset=0; _camera.Position=target+new Vector3(Mathf.Sin(yaw),.72f,Mathf.Cos(yaw))*48; _camera.LookAt(target); _phase=2; Animate(0);}
    internal (Vector3,float) M09Portrait(){var a=_actors[0];float yaw=MathF.Cos((2+a.Seed%101)*.48f)>=0?-Mathf.Pi/2:Mathf.Pi/2;return (_actorHeads[0]-Vector3.Up*.52f,yaw+Mathf.Pi+.29f);}
    internal void M09Default(CampusRenderSnapshot site){ _zoom=_targetZoom=StartingDistance(site); _yaw=.56f; _pan=_targetPan=Vector3.Zero; _phase=2; Present(site); }
    internal Image M09Image()=>_world.GetTexture().GetImage();
    internal int M09Count()=>_model.GetChildren().OfType<MultiMeshInstance3D>().Sum(n=>n.Multimesh.InstanceCount);
}
