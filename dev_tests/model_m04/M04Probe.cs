using Godot;
using System;
using System.IO;
using System.Linq;
using System.Diagnostics;
using System.Threading.Tasks;

public partial class GameManager
{
    internal CampusBuildPlan M04Plan(CampusPresetData.Entry entry)
    {
        var plan = MakeConstructionPresetPlan(entry.Configuration, new(0,0), PresetLocation(entry.Configuration.Tags.Location));
        TagPresetLevels(plan, null, entry.Id);
        return plan;
    }
}
internal partial class CampusView
{
    internal void M04Shot(CampusRenderSnapshot site, Vector3 center, float size)
    {
        Present(site);
        _zoom = _targetZoom = size;
        Present(site);
        _camera.HOffset = 0;
        _camera.Position = center + new Vector3(.48f,.68f,1)*100;
        _camera.LookAt(center);
    }
    internal void M04Default(CampusRenderSnapshot site)
    {
        Present(site);
        _zoom = _targetZoom = StartingDistance(site);
        _pan = _targetPan = Vector3.Zero;
        SetInspection(site.Survey != null);
        if (site.Survey != null) LocateSurvey();
        Present(site);
    }
    internal void M04Focus(Vector3 point)
    {
        Vector2 pixel=_world.Size/2;
        Vector3 ray=_camera.ProjectRayOrigin(pixel),dir=_camera.ProjectRayNormal(pixel);
        var shift=point-ray;_camera.Position+=shift-dir*shift.Dot(dir);
    }
    internal Image M04Image() => _world.GetTexture().GetImage();
    internal int M04Instances() => _model.FindChildren("*","MultiMeshInstance3D",true,false).Cast<MultiMeshInstance3D>().Sum(m=>m.Multimesh?.InstanceCount ?? 0);
}
public partial class M04Probe : Control
{
    private async Task M04Draw() => await ToSignal(RenderingServer.Singleton,RenderingServer.SignalName.FramePostDraw);
    public override async void _Ready()
    {
        GetTree().CreateTimer(180).Timeout += () => GetTree().Quit(3);
        try {
            DisplayServer.WindowSetVsyncMode(DisplayServer.VSyncMode.Disabled);
            Engine.MaxFps=0;
            var view=new CampusView(); AddChild(view); view.Size=new(1280,720);
            using var gm=new GameManager();
            string phase=OS.GetEnvironment("M04_PHASE");
            if(phase=="实建"){await M04Career(view);GetTree().Quit();return;}
            string dir=Path.GetFullPath(Path.Combine(ProjectSettings.GlobalizePath("res://"),"../../reports/M04/截图"));
            int maxInstances=0;CampusRenderSnapshot heavy=null;string heavyName=null;
            foreach(var entry in CampusPresetData.All.Skip(30)) {
                var plan=gm.M04Plan(entry);
                var blocks=plan.Levels.GroupBy(l=>l.Building).Select(g=>{var l=g.First();return new CampusBlock(2030,g.Count()){Building=g.Key,PresetId=entry.Id,Wall=l.Wall,Roof=l.Roof,Glass=l.Glass,Window=l.Window,Structure=l.Structure,FloorIds=g.Select(x=>x.Id).ToArray(),QuietFloors=g.Select(x=>x.Storey==5).ToArray()};}).ToArray();
                var site=new CampusRenderSnapshot(2030,2030,[],false,0,plan.Levels.Count+1,false,false,false,false,false,false,false,0,[],[],[],[],"glass",[],false,[],false,false,blocks,0){ExpansionPurchased=true};
                bool generic=phase=="原版默认";
                if(generic)site=site with{Blocks=blocks.Select(b=>b with{PresetId=null}).ToArray()};
                view.M04Default(site);await Capture("默认总览");Track(site,"总览");
                float height=blocks.Max(b=>b.Floors)*1.87f;
                if(phase=="后2"){view.M04Focus(new(29+(blocks.Length-1)*5,height*.48f,-3));await Capture("默认距离居中");}
                view.M04Shot(site,new(29+(blocks.Length-1)*5,height*.48f,-3),Math.Max(12+4*(blocks.Length-1),height*.95f+6));
                await Capture("总览");
                if(entry.Id=="BP39" || entry.Id=="BP40") {
                    for(int i=0;i<30;i++) await M04Draw();
                    var watch=Stopwatch.StartNew(); for(int i=0;i<120;i++) await M04Draw();watch.Stop();
                    GD.Print($"M04METRIC {entry.Id} fps={120/watch.Elapsed.TotalSeconds:F2} instances={view.M04Instances()}");
                    if(phase=="后") {
                        var genericSite=site with{Blocks=blocks.Select(b=>b with{PresetId=null}).ToArray()};
                        foreach(bool original in new[]{true,false,false,true,false,true,true,false}) {
                            view.M04Shot(original?genericSite:site,new(29+(blocks.Length-1)*5,height*.48f,-3),Math.Max(12+4*(blocks.Length-1),height*.95f+6));
                            for(int i=0;i<30;i++)await M04Draw();
                            watch.Restart();for(int i=0;i<300;i++)await M04Draw();watch.Stop();
                            GD.Print($"M04PAIR {entry.Id} {(original?"old":"new")} {300/watch.Elapsed.TotalSeconds:F2} {view.M04Instances()}");
                        }
                    }
                }
                foreach(var actual in plan.Levels.Where(l=>l.Building==1 && (l.Storey==0 || l.Storey==1 || l.Storey==16 || l==plan.Levels.Last(x=>x.Building==1)))){
                var level=generic?actual with{PresetId=null}:actual;var rooms=plan.Spaces.Where(s=>s.Level==level.Id).ToArray();var ids=rooms.Select(s=>s.Id).ToHashSet();
                var survey=new CampusSurveyView(level,rooms,plan.Openings.Where(o=>ids.Contains(o.From)||ids.Contains(o.To)).ToArray(),plan.Terminals.Where(t=>ids.Contains(t.Space)).ToArray(),plan.Awnings.Where(a=>a.Building==level.Building).ToArray(),0);
                var inside=site with{Survey=survey};view.M04Default(inside);await Capture("默认施工"+level.Storey);Track(inside,"施工"+level.Storey);
                if(level.Storey==0){view.M04Shot(inside,new(12,.65f,6),20);await Capture("施工");}
                }
                void Track(CampusRenderSnapshot candidate,string mode){int count=view.M04Instances();if(count>maxInstances){maxInstances=count;heavy=candidate;heavyName=entry.Id+"-"+mode;}}
                async Task Capture(string mode){for(int i=0;i<4;i++)await M04Draw();using var image=view.M04Image();if(image.SavePng(Path.Combine(dir,$"{phase}-{entry.Id}-{mode}.png"))!=Error.Ok)throw new IOException();}
            }
            if(heavy!=null && phase!="原版默认"){
                var old=heavy with{Survey=heavy.Survey is {} v?v with{Level=v.Level with{PresetId=null}}:null, Blocks=heavy.Blocks.Select(b=>b with{PresetId=null}).ToArray()};
                foreach(bool original in new[]{true,false,false,true,false,true,true,false}){
                    view.M04Default(original?old:heavy);
                    for(int i=0;i<45;i++)await M04Draw();var timer=Stopwatch.StartNew();for(int i=0;i<360;i++)await M04Draw();timer.Stop();
                    GD.Print($"M04HEAVY {phase} {heavyName} {(original?"original":"art")} fps={360/timer.Elapsed.TotalSeconds:F2} count={view.M04Instances()}");
                }
            }
            GetTree().Quit();
        } catch(Exception e){GD.PrintErr(e);GetTree().Quit(2);}
    }
}
