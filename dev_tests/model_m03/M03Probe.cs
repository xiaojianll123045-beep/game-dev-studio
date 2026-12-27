using System;
using System.Linq;
using System.IO;
using System.Diagnostics;
using System.Threading.Tasks;
using Godot;

public partial class GameManager {
    internal CampusBuildPlan M03Plan(CampusPresetData.Entry entry) {
        var preset = entry.Configuration;
        var plan = MakeConstructionPresetPlan(preset,new(0,0),PresetLocation(preset.Tags.Location));
        TagPresetLevels(plan,null,entry.Id);
        return plan;
    }
}
internal partial class CampusView {
    internal int M03Instances() => _model.FindChildren("*","MultiMeshInstance3D",true,false).OfType<MultiMeshInstance3D>().Sum(m=>m.Multimesh.InstanceCount);
    internal void M03Pose(float size, Vector3 center) {
        _zoom=_targetZoom=size; PlaceCamera(); _camera.HOffset=0;
        _camera.Position=center+new Vector3(.51f,.90f,.86f)*60; _camera.LookAt(center);
    }
    internal Image M03Image()=>_world.GetTexture().GetImage();
}
public partial class M03Probe : Node {
    private async Task M03Frame()=>await ToSignal(RenderingServer.Singleton,RenderingServer.SignalName.FramePostDraw);
    public override async void _Ready(){try {
        GetTree().CreateTimer(240).Timeout+=()=>GetTree().Quit(2);
        GlobalSettings.EnsureLoaded(); Loc.Init();
        DisplayServer.WindowSetVsyncMode(DisplayServer.VSyncMode.Disabled); Engine.MaxFps=0;
        var gm=GD.Load<PackedScene>("res://scenes/main.tscn").Instantiate<GameManager>();
        if(OS.GetEnvironment("M03_LIVE")=="1") {await M03Live(gm); GetTree().Quit();return;}
        var view=new CampusView{Size=new(1280,720)}; AddChild(view);
        var dest=Path.GetFullPath("../../reports/M03/截图"); string phase=OS.GetEnvironment("M03_PHASE");if(phase=="基线复核"){dest=Path.GetFullPath(".model-test/基线复核");Directory.CreateDirectory(dest);}
        foreach(var entry in CampusPresetData.All.Skip(20).Take(10)) {
            var plan=gm.M03Plan(entry); var level=plan.Levels.First(); var rooms=plan.Spaces.Where(r=>r.Level==level.Id).ToArray();
            var ids=rooms.Select(r=>r.Id).ToHashSet();
            var survey=new CampusSurveyView(level,rooms,plan.Openings.Where(o=>ids.Contains(o.From)||ids.Contains(o.To)).ToArray(),plan.Terminals.Where(t=>ids.Contains(t.Space)).ToArray(),plan.Awnings.Where(a=>a.Building==level.Building).ToArray(),0);
            int year=entry.Configuration.Tags.StyleDecade;
            var blocks=plan.Levels.GroupBy(l=>l.Building).Select(g=>new CampusBlock(year,g.Count()){Building=g.Key,PresetId=entry.Id,Wall=g.First().Wall,Glass=g.First().Glass,Window=g.First().Window,Roof=g.First().Roof,Structure=g.First().Structure,QuietFloors=g.Select(l=>l.Storey==5).ToArray()}).ToArray();
            var snap=new CampusRenderSnapshot(year,year,[],false,0,1+plan.Levels.Count,false,false,false,false,false,false,false,1,[],[],[],[],"glass",[],false,[],false,true,blocks,0,entry.Configuration.Bridges.Select(b=>new CampusPassage(0,1)).ToArray()){ExpansionPurchased=true};
            foreach(bool close in new[]{true,false}) {
                float h=blocks.Max(b=>b.Floors)*1.87f; float size=close?18:Math.Max(blocks.Length>1?19:12,h*.85f+6);
                var center=close?new Vector3(12,.5f,7):new Vector3(29+5*(blocks.Length-1),h*.48f,-3);
                var s=snap with {Survey=close?survey:null}; view.M03Pose(size,center);view.Present(s);view.M03Pose(size,center);
                for(int f=0;f<8;f++)await M03Frame();
                string mode=close?"施工":"总览";
                using var image=view.M03Image(); var path=Path.Combine(dest,$"{phase}-{entry.Id}-{mode}.png"); if(image.SavePng(path)!=Error.Ok)throw new IOException(path);
                if(entry.Id=="BP29"&&!close){for(int f=0;f<30;f++)await M03Frame();var clock=Stopwatch.StartNew();for(int f=0;f<180;f++)await M03Frame();GD.Print($"M03_PERF {180/clock.Elapsed.TotalSeconds:F2} FPS {view.M03Instances()} instances");}
                view.M03Default(s,close);
                for(int f=0;f<6;f++)await M03Frame();
                GD.Print($"M03_COUNT {entry.Id} {mode} {view.M03Instances()}");
                if(OS.GetEnvironment("M03_BENCH")=="1" && (entry.Id=="BP23" && close || entry.Id=="BP29" && !close)) {
                    for(int f=0;f<90;f++)await M03Frame();double[] rate=new double[5];
                    for(int run=0;run<rate.Length;run++){var timer=Stopwatch.StartNew();for(int f=0;f<180;f++)await M03Frame();rate[run]=180/timer.Elapsed.TotalSeconds;}
                    GD.Print($"M03_BENCH {entry.Id} {mode} median={rate.Order().ElementAt(2):F2} instances={view.M03Instances()} samples={string.Join(",",rate.Select(value=>value.ToString("F1")))}");
                }
                using var standard=view.M03Image(); standard.SavePng(Path.Combine(dest,$"{phase}-{entry.Id}-默认{mode}.png"));
            }
            foreach(var upper in plan.Levels.Where(l=>l.Building==level.Building && l.Storey>0 && (l.Storey==1 || l.Storey==blocks[0].Floors-1))) {
                var spaces=plan.Spaces.Where(r=>r.Level==upper.Id).ToArray();var set=spaces.Select(r=>r.Id).ToHashSet();
                var floor=new CampusSurveyView(upper,spaces,plan.Openings.Where(o=>set.Contains(o.From)||set.Contains(o.To)).ToArray(),plan.Terminals.Where(t=>set.Contains(t.Space)).ToArray(),[],0);
                view.M03Default(snap with {Survey=floor},true);for(int f=0;f<4;f++)await M03Frame();
                using var img=view.M03Image();img.SavePng(Path.Combine(dest,$"{phase}-{entry.Id}-楼层{upper.Storey+1}.png"));
            }
        }
        gm.Free();GD.Print("M03_PASS");GetTree().Quit();
    } catch(Exception e){GD.PrintErr(e);GetTree().Quit(1);}}
}
