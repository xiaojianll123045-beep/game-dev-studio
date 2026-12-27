using Godot;
using System;
using System.IO;
using System.Linq;
using System.Diagnostics;
using System.Threading.Tasks;

public partial class M06Probe : Node
{
    public override async void _Ready()
    {
        GetTree().CreateTimer(240).Timeout += () => GetTree().Quit(2);
        try {
            string phase=OS.GetEnvironment("M06_PHASE");
            string tag=phase switch {"round2"=>"后2", "round1"=>"基线1", "round0"=>"基线0", "after"=>"后", _=>"前"};
            string dir = Path.GetFullPath(Path.Combine(ProjectSettings.GlobalizePath("res://"), "../../reports/M06/截图"));
            var view = new CampusView { Size = new(1280,720) }; AddChild(view);
            async Task Shot(string name, Vector3 focus, float size) {
                view.M06Camera(focus,size);
                for(int i=0;i<2;i++) await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                using var img=view.M06Image();
                if(img.SavePng(Path.Combine(dir,tag+"-"+name+".png"))!=Error.Ok)throw new IOException(name);
            }
            string[][] groups = ["desk meeting_table chair cabinet parts_cabinet locker network build_rack bookshelf".Split(), "water_cooler coat_rack microphone debug_terminal monitors devkit extinguisher detector sprinkler".Split(), "generator ups exhaust filter recovery printer copier fax alarm_panel".Split()];
            using var gm=new GameManager();
            if(phase.StartsWith("round", StringComparison.Ordinal)) {
                await M06RoundSamples(view,gm,tag,dir,groups.SelectMany(g=>g).ToArray());
                if(phase!="round2"){GD.Print("M06 matrix finished");GetTree().Quit();return;}
            }
            foreach(var g in groups){
                view.M06Gallery(g); await Shot("设备组-"+g[0],new(0,.6f,0),6.5f);
                for(int i=0;i<g.Length;i++)await Shot(g[i],CampusView.M06Spot(i)+Vector3.Up*.57f,1.75f);
            }
            foreach(var id in new[]{"BP01","BP18","BP40"}){
                var survey=gm.M06Plan(id);
                foreach(int work in (id=="BP40" ? new[]{0,GameManager.BuildRules.StageMonths.Sum(),GameManager.BuildRules.StageMonths[2]+1,1}:new[]{0})){
                    var s=survey with {Work=work};
                    var snap=new CampusRenderSnapshot(2020,2020,[],false,0,1,false,false,false,false,false,false,false,1,[],[],[],[],"",[],false,[],false,false,[],0){Survey=s,Construction=work>0?[new([1],CampusWorkDisplay.StageAt(work,GameManager.BuildRules.StageMonths),false)]:[]};
                    view.Present(snap);await Shot(id+"-"+work,new(12,.4f,7),19); await Shot(id+"-"+work+"-立面",new(12,.3f,7+(float)Math.Min(6.5,11*(s.Level.Outline.Max(p=>p.Z)-s.Level.Outline.Min(p=>p.Z))/(s.Level.Outline.Max(p=>p.X)-s.Level.Outline.Min(p=>p.X)))),5);
                    if(id=="BP40"&&work==GameManager.BuildRules.StageMonths[2]+1){view.M06Camera(new(12,.4f,7),19);for(int j=0;j<45;j++)await ToSignal(RenderingServer.Singleton,RenderingServer.SignalName.FramePostDraw);var watch=Stopwatch.StartNew();for(int j=0;j<150;j++)await ToSignal(RenderingServer.Singleton,RenderingServer.SignalName.FramePostDraw);GD.Print($"M06 FPS={150/watch.Elapsed.TotalSeconds:F2} instances={view.M06Count()}");}
                }
            }
            GD.Print("M06 finished");GetTree().Quit();
        }catch(Exception ex){GD.PushError(ex.ToString());GetTree().Quit(1);}
    }
}
public partial class GameManager {
    internal CampusSurveyView M06Plan(string id){var p=MakeConstructionPresetPlan(CampusPresetData.All.First(e=>e.Id==id).Configuration,new(0,0),"urban"); TagPresetLevels(p,null,id);var level=p.Levels.OrderBy(l=>Math.Abs(l.Storey)).First();var rooms=p.Spaces.Where(r=>r.Level==level.Id).ToArray();var ids=rooms.Select(r=>r.Id).ToHashSet();return new(level,rooms,p.Openings.Where(o=>ids.Contains(o.From)||ids.Contains(o.To)).ToArray(),p.Terminals.Where(t=>ids.Contains(t.Space)).ToArray(),p.Awnings.Where(a=>a.Building==level.Building).ToArray(),0);}
}
internal partial class CampusView {
    internal static Vector3 M06Spot(int i)=>new((i%3-1)*2.45f,0,(i/3-1)*2.0f);
    internal void M06Gallery(string[] group){foreach(var child in _model.GetChildren()){_model.RemoveChild(child);child.QueueFree();}foreach(var list in _instances.Values)list.Clear();foreach(var batch in _custom.Values)batch.Parts.Clear();_frame=Transform3D.Identity;Box(0,-.1f,0,8,.18f,6.3f,"b1aa97");for(int i=0;i<group.Length;i++){var pos=M06Spot(i);_frame=At(pos.X,0,pos.Z);SurveyEquipment(group[i]);}_frame=Transform3D.Identity;MakeBatches();_palette.Upload();}
    internal void M06Camera(Vector3 focus,float size){_camera.HOffset=0;_camera.Size=size;_camera.Position=focus+new Vector3(.38f,.65f,1)*42;_camera.LookAt(focus);}
    internal Image M06Image()=>_world.GetTexture().GetImage();
    internal int M06Count()=>_model.FindChildren("*","MultiMeshInstance3D",true,false).OfType<MultiMeshInstance3D>().Sum(m=>m.Multimesh?.InstanceCount??0);
}
