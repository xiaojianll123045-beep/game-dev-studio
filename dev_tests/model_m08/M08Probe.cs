using Godot;
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Diagnostics;

public partial class M08Probe : Node
{
    public override async void _Ready()
    {
        GetTree().CreateTimer(160).Timeout += () => GetTree().Quit(2);
        try {
            var phase=OS.GetEnvironment("M08_PHASE") switch { "r2"=>"后2", "r1"=>"复拍一", "r0"=>"复拍前", _=>throw new ArgumentException("Use r0, r1 or r2") };
            string path=Path.GetFullPath(Path.Combine(ProjectSettings.GlobalizePath("res://"),"../../reports/M08/截图"));
            var view=new CampusView { Size=new(1280,720) }; AddChild(view);
            DisplayServer.WindowSetVsyncMode(DisplayServer.VSyncMode.Disabled); Engine.MaxFps=0;
            var site=new CampusRenderSnapshot(2025,2000,[],false,12,1,true,true,true,true,true,false,false,1,[],[],[],[],"glass",[],false,[],false,false,[],1){Plant=new(2,800,2,3,4,true,true), ExpansionPurchased=true,Climate=new(false,false,false,[new(-1,"duct",false,true),new(-1,"refrigerant",true,false,new(5,2))])};
            async Task Frame()=>await ToSignal(RenderingServer.Singleton,RenderingServer.SignalName.FramePostDraw);
            async Task Shot(string name, CampusRenderSnapshot s,float x,float y,float z,float size,float yaw=.45f){
                view.M08ProbeCamera(s,new(x,y,z),size,yaw); for(int i=0;i<10;i++)await Frame();
                using var img=view.M08ProbeImage(); if(img.SavePng(Path.Combine(path,$"{phase}-{name}.png"))!=Error.Ok)throw new IOException(name);
            }
            if(OS.GetEnvironment("M08_BENCH")!="1") {
            foreach(int t in new[]{0,1,2}){
                var variant=site with {Plant=site.Plant with {WaferTier=t, CloudHalls=t==2?4:t+1},Year=t==0?1988:t==1?2012:2025};
                await Shot($"默认园区{t}",variant,0,0,0,0);
                await Shot($"默认厂区{t}",variant,-8,1,-3,-1);
                await Shot($"默认东区{t}",variant,36,1,8,-1);
                await Shot($"园区{t}",variant,16,1,3,52,.14f);await Shot($"晶圆{t}",variant,-9,2,-6,8);
                await Shot($"机房{t}",variant,30+(variant.Plant.CloudHalls-1)*2.25f,2,9,t==2?12:9);
            }
            await Shot("运输车",site,-8,.5f,-1.44f,3.1f,1.55f);
            await Shot("物流线",site,-8,.5f,-1.5f,7.7f,1.55f);
            await Shot("液冷近景",site,30,2.5f,9,8,.62f);
            await Shot("冬季厂区",site with {Climate=site.Climate with {Snow=true}},-9,2,-6,9,.65f);
            await Shot("排风",site,-11.2f,4.5f,-6,4.6f);
            await Shot("红色警报",site,14.84f,3.65f,-6.13f,2.8f);
            await Shot("黄色警报",site with {Plant=site.Plant with {RedAlert=false}},14.84f,3.65f,-6.13f,2.8f);
            await Shot("停工",site with {IdleFab=true},-9,2,-6,8);
            await Shot("三栋机房",site with {Plant=site.Plant with {CloudHalls=3}},34.5f,2,9,11);
            await Shot("三栋总览",site with {Plant=site.Plant with {CloudHalls=3}},16,1,3,52,.14f);
            await Shot("封装",site,-9,1.6f,2,5.4f);await Shot("实验室",site,12,2,-8,7);
            await Shot("历史馆",site,-9,1.5f,10,5.4f);await Shot("受限电网",site,48,1.4f,9,6.5f);
            await Shot("变电站",site,26,1,11,4.8f);await Shot("暖通",site,3.5f,1.5f,-.5f,4,-2.8f);
            await Shot("雪景",site with {Climate=site.Climate with {Snow=true}},9,1,5,24);
            }
            var heavy=site with {Climate=site.Climate with {Snow=true}};
            await Shot("冬季园区",heavy,16,1,3,31,.14f);
            var sw=Stopwatch.StartNew();while(sw.Elapsed.TotalSeconds<2)await Frame();sw.Restart(); int frames=0;while(sw.Elapsed.TotalSeconds<5){await Frame();frames++;} sw.Stop();
            File.AppendAllText(Path.Combine(path,"..",phase+"-性能.txt"),$"1280x720 {frames/sw.Elapsed.TotalSeconds:F2} FPS, {view.M08ProbeCount()} instances\n"); GetTree().Quit();
        } catch(Exception e){GD.PushError(e.ToString());GetTree().Quit(1);}
    }
}
internal partial class CampusView
{
    internal void M08ProbeCamera(CampusRenderSnapshot s,Vector3 center,float zoom,float yaw){
        bool original=zoom==0, panOnly=zoom<0;
        if(zoom<=0)zoom=StartingDistance(s);
        _yaw=original||panOnly?.56f:yaw;
        _pan=_targetPan=Vector3.Zero;
        _zoom=_targetZoom=zoom;Present(s);_zoom=_targetZoom=zoom;PlaceCamera();
        if(original)return;
        if(panOnly){_camera.TranslateObjectLocal(new(-_camera.HOffset,0,0));_camera.HOffset=0; _camera.Position=center+new Vector3(Mathf.Sin(_yaw),.76f,Mathf.Cos(_yaw))*34;_camera.LookAt(center);return;}
        _camera.Position=center+new Vector3(Mathf.Sin(yaw),.78f,Mathf.Cos(yaw))*60;_camera.LookAt(center);_camera.HOffset=0;
        _phase=1.2f; _freightPhase=.2f;
    }
    internal Image M08ProbeImage()=>_world.GetTexture().GetImage();
    internal int M08ProbeCount()=>_model.GetChildren().OfType<MultiMeshInstance3D>().Sum(n=>n.Multimesh.InstanceCount);
}
