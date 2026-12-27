using Godot;
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

public partial class M05Probe : Node
{
    public override async void _Ready()
    {
        GetTree().CreateTimer(110).Timeout += () => GetTree().Quit(2);
        try {
            var view = new CampusView(); AddChild(view); view.Size = new(1280,720);
            Engine.MaxFps = 0;
            DisplayServer.WindowSetVsyncMode(DisplayServer.VSyncMode.Disabled);
            CampusBlock[] blocks = [new(1984,3){Building=3,Region="EU",Wall="brick",Roof="pitched"},new(1997,2){Building=12,Region="EM",Division="Hardware",Wall="precast",Roof="skylight"},new(2007,4){Building=17,Region="NA",Division="Cloud",Wall="curtain",Roof="flat"},new(2022,4){Building=24,Region="EA",Division="Chip",Roof="pv"}];
            CampusRenderSnapshot site = new(2024,1998,[],false,50,4,false,false,false,false,false,false,false,1,[],[],[],[],"glass",[],false,[],false,false,blocks,0,[new(0,1),new(1,2),new(2,3)]);
            string phase=OS.GetEnvironment("M05_PHASE");
            string folder=Path.GetFullPath(ProjectSettings.GlobalizePath("res://../../reports/M05/截图"));
            async Task Shot(string name,Vector3 center,float size,float yaw) {
                if(size==0) view.M05DefaultPose(site); else view.M05ProbePose(site,center,size,yaw);
                for(int i=0;i<100;i++)view._Process(1.0/30);
                for(int i=0;i<8;i++) await ToSignal(RenderingServer.Singleton,RenderingServer.SignalName.FramePostDraw);
                using var image=view.M05ProbeImage();
                if(image.SavePng(Path.Combine(folder,$"{phase}-{name}.png"))!=Error.Ok) throw new IOException(name);
            }
            await Shot("街区",new(44,3,-3),34,.38f);
            await Shot("砖楼",new(29,3,-3),10,.48f);
            await Shot("框架楼",new(39,2,-3),9,.48f);
            await Shot("云楼",new(49,4,-3),12,.48f);
            await Shot("环塔",new(59,4,-3),12,.48f);
            await Shot("连廊",new(34,2,-3),5,.07f);
            site=site with { Blocks=Enumerable.Range(0,10).Select(i=>blocks[i%4] with {Floors=20, Building=50+i}).ToArray() };
            await Shot("高层总览",new(49,16,-6),55,.45f);
            for(int i=0;i<60;i++) await ToSignal(RenderingServer.Singleton,RenderingServer.SignalName.FramePostDraw);
            var timer=System.Diagnostics.Stopwatch.StartNew();
            for(int i=0;i<240;i++) await ToSignal(RenderingServer.Singleton,RenderingServer.SignalName.FramePostDraw);
            GD.Print($"M05 FPS={240/timer.Elapsed.TotalSeconds:F2} INSTANCES={view.M05ProbeCount()} SIZE={view.Size}");
            site=site with { Blocks=blocks };
            await Shot("默认街区",default,0,0);
            string[] regions=RegionalMarket.Regions.ToArray();
            CampusBlock specimen=new(2005,4){Building=7,Division="Studio"};
            site=site with { Blocks=regions.Select(r=>specimen with {Region=r}).ToArray(), Passages=[] };
            await Shot("默认五区",default,0,0);
            for(int i=0;i<regions.Length;i++)await Shot("地区-"+regions[i],new(29+10*i,4,-3),12,.48f);
            site=site with { Blocks=Enumerable.Range(1,6).Select(id=>specimen with {Building=id,Region="NA"}).ToArray() };
            await Shot("默认六栋",default,0,0);
            await Shot("六栋街区",new(48,4,-6),32,-.27f);
            for(int i=0;i<6;i++)await Shot("变体-"+(i+1),new(29+i%5*10,4,-3-i/5*9),12,.48f);
            site=site with { Blocks=[blocks[0] with {QuietFloors=[false,true,false]},blocks[3] with {QuietFloors=[false,false,true,false]}] };
            await Shot("停工日景",new(34,4,-3),15,.19f);
            site=site with {Night=true};
            await Shot("停工夜景",new(34,4,-3),15,.19f);
            site=site with { Night=false, Blocks=regions.Select(r=>specimen with {Year=2022,Region=r}).ToArray() };
            await Shot("默认五区环塔",default,0,0);
            for(int i=0;i<regions.Length;i++)await Shot("环塔-"+regions[i],new(29+i*10,4,-3),13,.48f);
            site=site with { Blocks=Enumerable.Range(0,10).Select(i=>blocks[i%4] with {Floors=20,Building=50+i}).ToArray(),Passages=[new(0,1),new(1,2),new(2,3)],Night=true };
            await Shot("夜间高层",new(49,16,-6),55,.45f);
            for(int i=0;i<60;i++)await ToSignal(RenderingServer.Singleton,RenderingServer.SignalName.FramePostDraw);
            timer.Restart();
            for(int i=0;i<240;i++)await ToSignal(RenderingServer.Singleton,RenderingServer.SignalName.FramePostDraw);
            GD.Print($"M05 NIGHT FPS={240/timer.Elapsed.TotalSeconds:F2} INSTANCES={view.M05ProbeCount()}");
            GetTree().Quit();
        } catch(Exception e){ GD.PrintErr(e); GetTree().Quit(1); }
    }
}
internal partial class CampusView
{
    internal void M05ProbePose(CampusRenderSnapshot site,Vector3 center,float size,float yaw) {
        _zoom=_targetZoom=size; _yaw=yaw; Present(site); _zoom=_targetZoom=size; Present(site);
        _camera.Size=size; _camera.HOffset=0; _camera.Position=center+new Vector3(Mathf.Sin(yaw),.79f,Mathf.Cos(yaw))*64; _camera.LookAt(center);
    }
    internal void M05DefaultPose(CampusRenderSnapshot site) {
        _pan=_targetPan=Vector3.Zero; _yaw=.56f; _zoom=_targetZoom=StartingDistance(site); Present(site);
        GD.Print($"DEFAULT zoom={_zoom} lod={_lod}");
    }
    internal int M05ProbeCount()=>_model.FindChildren("*","MultiMeshInstance3D",true,false).OfType<MultiMeshInstance3D>().Sum(n=>n.Multimesh.InstanceCount);
    internal Image M05ProbeImage()=>_world.GetTexture().GetImage();
}
