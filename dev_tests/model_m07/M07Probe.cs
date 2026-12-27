using Godot;
using System;
using System.Linq;
using System.Threading.Tasks;
using System.Diagnostics;
using System.IO;

public partial class M07Probe : Node
{
    private CampusView view;
    private async Task Frame() => await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
    public override async void _Ready()
    {
        GetTree().CreateTimer(150).Timeout += () => GetTree().Quit(3);
        try {
            GetWindow().ContentScaleMode = Window.ContentScaleModeEnum.Disabled;
            view = new CampusView { Size = new(1280,720) }; AddChild(view);
            var prefix = OS.GetEnvironment("M07_PHASE");
            var dir = Path.GetFullPath(Path.Combine(ProjectSettings.GlobalizePath("res://"),"../../reports/M07/截图"));
            async Task Shot(string label,CampusRenderSnapshot s,float zoom,Vector3 target,float yaw=.55f,bool measure=false) {
                view.Present(s); if(zoom==0)view.M07Default();else view.M07Camera(zoom,target,yaw); view.Present(s);
                for(int i=0;i<8;i++) await Frame();
                using var image=view.M07Image();
                if(image.SavePng(Path.Combine(dir,$"{prefix}-{label}.png"))!=Error.Ok)throw new IOException(label);
                GD.Print($"M07 {label} {image.GetSize()} instances={view.M07Count()}");
                if(measure){for(int i=0;i<60;i++)await Frame();var watch=Stopwatch.StartNew();for(int i=0;i<240;i++)await Frame();GD.Print($"M07 FPS {label} {240/watch.Elapsed.TotalSeconds:F2}");}
            }
            var baseSite=new CampusRenderSnapshot(1975,1975,[],false,0,1,false,false,false,false,false,false,false,0,[],[],[],[],"brick",[],false,[],false,false,[],0);
            bool defaultsOnly=prefix!="后2";
            for(int year=1975;year<=2025;year+=10){var s=baseSite with {Year=year,BuiltYear=year,StarterGarage=true};await Shot($"车库{year}-默认",s,0,default);if(defaultsOnly)continue;await Shot($"车库{year}-近",s,4.6f,new(2.65f,1.1f,2.35f));await Shot($"车库{year}-全",s,7.8f,new(3,.8f,2.5f));}
            await Shot("旧车库-默认",baseSite,0,default);await Shot("作业坪-默认距离",baseSite,12.8f,new(15,1,-2),2.96f);
            if(!defaultsOnly){await Shot("旧车库-近",baseSite,8,new(4,1,3));await Shot("旧车库-全",baseSite,23,new(12,1,5),.55f,true);
            await Shot("作业坪-近",baseSite,8.8f,new(15,.8f,-2.5f),2.96f);await Shot("作业坪-全",baseSite,23,new(12,1,3),2.96f); }
            foreach(var facade in new[]{"glass","wood"}){var s=baseSite with {ExpansionPurchased=true,Facade=facade,BuiltYear=2010};await Shot("工作室"+facade+"-默认",s,0,default);await Shot("工作室"+facade+"1985-默认",s with {BuiltYear=1985},0,default);if(defaultsOnly)continue;await Shot("工作室"+facade+"-近",s,8,new(6,1,1));await Shot("工作室"+facade+"-全",s,23,new(12,1,7));}
            var gallery=baseSite with {Gallery=true,ArchiveIds=["core/sample","device/sample","award/sample","game/sample"]};await Shot("展厅-默认",gallery,0,default,measure:true);if(!defaultsOnly){await Shot("展厅-近",gallery,5,new(12,1,13));await Shot("展厅-全",gallery,23,new(12,1,7));}
            GetTree().Quit();
        } catch(Exception e){GD.PushError(e.ToString());GetTree().Quit(2);}
    }
}
internal partial class CampusView
{
    internal void M07Default(){_inspection=false;_zoom=_targetZoom=StartingDistance(_snapshot);_pan=_targetPan=Vector3.Zero;_yaw=.56f;PlaceCamera();}
    internal void M07Camera(float zoom,Vector3 target,float yaw){_yaw=yaw;_zoom=_targetZoom=zoom;_inspection=false;_pan=_targetPan=Vector3.Zero;PlaceCamera();var center=_camera.Position+_camera.GlobalBasis.Z*(-Math.Max(34,zoom)*new Vector3(Mathf.Sin(yaw),Mathf.Lerp(.76f,1.17f,Mathf.SmoothStep(0,1,Mathf.InverseLerp(21,58,Math.Clamp(zoom,21,58)))),Mathf.Cos(yaw)).Length());_pan=_targetPan=target-center+_camera.GlobalBasis.X*(-_camera.HOffset);PlaceCamera();}
    internal Image M07Image()=>_world.GetTexture().GetImage();
    internal int M07Count()=>_model.FindChildren("*","MultiMeshInstance3D",true,false).OfType<MultiMeshInstance3D>().Sum(n=>n.Multimesh?.InstanceCount??0);
}
