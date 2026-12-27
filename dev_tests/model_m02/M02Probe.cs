using Godot;
using System;
using System.IO;
using System.Linq;
using System.Diagnostics;

public partial class GameManager
{
    internal CampusBuildPlan M02Plan(CampusPresetData.Entry e) {
        _calendar = new(0, 0, e.Configuration.Tags.StyleDecade, StudioScenarioKind.Industry);
        var p = MakeConstructionPresetPlan(e.Configuration, new(0,0), PresetLocation(e.Configuration.Tags.Location));
        TagPresetLevels(p,null,e.Id);
        return p;
    }
}
internal partial class CampusView
{
    internal void M02Frame(Vector3 center,float size) {
        _camera.Size=size; _camera.HOffset=0; _camera.VOffset=0;
        _camera.Position=center+new Vector3(18,24,34); _camera.LookAt(center);
        SetProcess(false);
    }
    internal void M02Default(CampusRenderSnapshot snapshot,bool inspection) {
        _zoom=_targetZoom=StartingDistance(snapshot); _pan=_targetPan=Vector3.Zero; _yaw=.56f;
        SetInspection(inspection); Present(snapshot); PlaceCamera(); SetProcess(false);
    }
    internal Image M02Image()=>_world.GetTexture().GetImage();
    internal int M02Count()=>_model.GetChildren().OfType<MultiMeshInstance3D>().Sum(m=>m.Multimesh.InstanceCount);
}
public partial class M02Probe : Node
{
    public override async void _Ready() {
        GetTree().CreateTimer(240).Timeout+=()=>GetTree().Quit(2);
        try {
            DisplayServer.WindowSetVsyncMode(DisplayServer.VSyncMode.Disabled); Engine.MaxFps=0;
            GetWindow().ContentScaleMode=Window.ContentScaleModeEnum.Disabled;
            var view=new CampusView {Size=new(1280,720)}; AddChild(view);
            using var game=new GameManager();
            string dir=Path.GetFullPath("../../reports/M02/截图"), phase=OS.GetEnvironment("M02_PHASE");
            if(phase=="性能") {await M02Benchmark(view,game);GetTree().Quit();return;}
            if(phase=="实建") {await M02Career(view,dir);GetTree().Quit();return;}
            foreach(var e in CampusPresetData.All.Skip(10).Take(10)) {
                var plan=game.M02Plan(e); var groups=plan.Levels.GroupBy(l=>l.Building).ToArray();
                var blocks=groups.Select(g=>{var l=g.First();return new CampusBlock(e.Configuration.Tags.StyleDecade,g.Count()) {Building=g.Key,PresetId=e.Id,Wall=l.Wall,Roof=l.Roof,Glass=l.Glass,Structure=l.Structure,Window=l.Window, QuietFloors=g.Select((_,i)=>i==5).ToArray()};}).ToArray();
                var snap=new CampusRenderSnapshot(1999,1990,[],false,0,blocks.Sum(b=>b.Floors)+1,false,false,false,false,false,false,false,0,[],[],[],[],"brick",[],false,[],false,false,blocks,0,e.Configuration.Bridges.Select(_=>new CampusPassage(0,1)).ToArray()){ExpansionPurchased=true};
                var level=groups[0].First(l=>l.Storey==0); var spaces=plan.Spaces.Where(s=>s.Level==level.Id).ToArray();var ids=spaces.Select(s=>s.Id).ToHashSet();
                var survey=new CampusSurveyView(level,spaces,plan.Openings.Where(o=>ids.Contains(o.From)||ids.Contains(o.To)).ToArray(),plan.Terminals.Where(t=>ids.Contains(t.Space)).ToArray(),plan.Awnings.Where(a=>a.Building==level.Building).ToArray(),0);
                if(phase=="基线") {snap=snap with {Blocks=blocks.Select(b=>b with {PresetId=null}).ToArray()};survey=survey with {Level=level with {PresetId=null}};}
                foreach(bool near in new[]{false,true}) {
                    var shot=snap with { Survey=near?survey:null };
                    view.M02Default(shot,true);
                    await M02Save(view,Path.Combine(dir,$"{phase}-{e.Id}-默认{(near?"施工":"总览")}.png"));
                    if(phase=="后2" && near) {
                        foreach(var l in groups[0].Where(l=>l.Storey!=0 && (l.Storey==groups[0].Max(k=>k.Storey)||l.Storey==1||l.Storey==-1))) {
                            var rs=plan.Spaces.Where(r=>r.Level==l.Id).ToArray();var ri=rs.Select(r=>r.Id).ToHashSet();
                            var floor=new CampusSurveyView(l,rs,plan.Openings.Where(o=>ri.Contains(o.From)||ri.Contains(o.To)).ToArray(),plan.Terminals.Where(t=>ri.Contains(t.Space)).ToArray(),[],0);
                            view.M02Default(snap with {Survey=floor},true);await M02Save(view,Path.Combine(dir,$"后2-{e.Id}-楼层{l.Storey+ (l.Storey<0?0:1)}.png"));
                        }
                        view.M02Default(shot,true);
                    }
                    float h=blocks.Max(b=>b.Floors)*1.87f;
                    view.M02Frame(near?new(12,.6f,7):new(29+(blocks.Length-1)*5,h*.47f,-3),near?19:Math.Max(10+blocks.Length*1.5f,h*1.05f+5));
                    for(int i=0;i<5;i++) await ToSignal(RenderingServer.Singleton,RenderingServer.SignalName.FramePostDraw);
                    if(!near && e.Id=="BP19") { var clock=Stopwatch.StartNew();int frames=0;do {await ToSignal(RenderingServer.Singleton,RenderingServer.SignalName.FramePostDraw);frames++;}while(clock.Elapsed.TotalSeconds<6);GD.Print($"M02 PERF {frames/clock.Elapsed.TotalSeconds:F2} FPS {view.M02Count()} instances"); }
                    using var image=view.M02Image(); string file=Path.Combine(dir,$"{phase}-{e.Id}-{(near?"施工":"总览")}.png");if(image.SavePng(file)!=Error.Ok) throw new IOException(file);
                    if(!near && blocks.Length>1 && phase=="后2") {
                        view.M02Frame(new(29+(blocks.Length-1)*5,h*.47f,-3),blocks.Length==3?24:18);
                        for(int i=0;i<4;i++)await ToSignal(RenderingServer.Singleton,RenderingServer.SignalName.FramePostDraw);
                        using var wide=view.M02Image(); if(wide.SavePng(Path.Combine(dir,$"{phase}-{e.Id}-全园区.png"))!=Error.Ok)throw new IOException(e.Id);
                    }
                }
            }
            GD.Print("M02 DONE"); GetTree().Quit();
        } catch(Exception e){ GD.PushError(e.ToString());GetTree().Quit(1); }
    }
}
