using Godot;
using System;
using System.Linq;
using System.IO;
using System.Diagnostics;
using System.Threading.Tasks;

public partial class M06Probe
{
    private async Task M06RoundSamples(CampusView view,GameManager gm,string tag,string dir,string[] equipment)
    {
        var baseline=gm.M06Plan("BP01");
        async Task Capture(string name,CampusSurveyView survey,bool measure=false){
            var work=survey.Work;
            var snap=new CampusRenderSnapshot(2020,2020,[],false,0,1,false,false,false,false,false,false,false,1,[],[],[],[],"",[],false,[],false,false,[],0){Survey=survey,Construction=work==0?[]:[new([1],CampusWorkDisplay.StageAt(work,GameManager.BuildRules.StageMonths),false)]};
            view.Present(snap);view.M06Default();
            for(int i=0;i<3;i++)await ToSignal(RenderingServer.Singleton,RenderingServer.SignalName.FramePostDraw);
            using var img=view.M06Image();if(img.SavePng(Path.Combine(dir,tag+"-默认-"+name+".png"))!=Error.Ok)throw new IOException(name);
            if(measure){for(int i=0;i<30;i++)await ToSignal(RenderingServer.Singleton,RenderingServer.SignalName.FramePostDraw);var watch=Stopwatch.StartNew();for(int i=0;i<180;i++)await ToSignal(RenderingServer.Singleton,RenderingServer.SignalName.FramePostDraw);GD.Print($"M06 default {name} {180/watch.Elapsed.TotalSeconds:F2} FPS {view.M06Count()} instances");}
        }
        foreach(var key in CampusConstructionProjection.Walls.Split()) await Capture("wall-"+key,baseline with{Level=baseline.Level with{Wall=key}});
        foreach(var key in CampusConstructionProjection.Windows.Split()) await Capture("window-"+key,baseline with{Level=baseline.Level with{Window=key}});
        foreach(var key in CampusConstructionProjection.Glass.Split()) await Capture("glass-"+key,baseline with{Level=baseline.Level with{Glass=key}});
        foreach(var key in CampusConstructionProjection.Roofs.Split()) await Capture("roof-"+key,baseline with{Level=baseline.Level with{Roof=key}});
        foreach(var key in CampusConstructionProjection.Structures.Split()) await Capture("structure-"+key,baseline with{Level=baseline.Level with{Structure=key}});
        for(int mm=0;mm<=240;mm++)await Capture("mm-"+mm,baseline with{Level=baseline.Level with{InsulationMm=mm}});
        foreach(var kind in CampusConstructionProjection.Doors.Split())await Capture("door-"+kind,baseline with{Doors=baseline.Doors.Select(o=>o.To==0?o with{Kind=kind}:o).ToArray()});
        foreach(var id in new[]{"BP01","BP18","BP40"})await Capture(id,gm.M06Plan(id));
        var large=gm.M06Plan("BP40");foreach(int w in new[]{4,2,1})await Capture("stage-"+w,large with{Work=w},true);
        var equipped=gm.M06EquipmentPlan(equipment);await Capture("equipment",equipped,true);
        var lift=gm.M06Plan("BP04");var existing=lift.Doors.First(o=>o.Kind=="P1");
        foreach(string kind in CampusConstructionProjection.Stairs.Split().Concat(GameManager.BuildRules.Lifts.Select(l=>l.Id)).Distinct())await Capture("access-"+kind,lift with{Doors=lift.Doors.Select(o=>o==existing?o with{Kind=kind}:o).ToArray()});
    }
}
public partial class GameManager
{
    internal CampusSurveyView M06EquipmentPlan(string[] kinds){
        var view=M06Plan("BP04");var plan=MakeConstructionPresetPlan(CampusPresetData.All.First(e=>e.Id=="BP04").Configuration,new(0,0),"urban");
        plan.Terminals.Clear();int index=0;
        foreach(var room in view.Spaces.Where(r=>r.Kind!="corridor")){
            var ring=room.Outline;double left=ring.Min(p=>p.X),right=ring.Max(p=>p.X),near=ring.Min(p=>p.Z),far=ring.Max(p=>p.Z);
            for(double z=near+1;z<far-.68;z+=1.7)for(double x=left+1;x<right-.68;x+=1.8){if(index==kinds.Length)break;var at=new CampusPoint(x,z);if(CampusBoundary.Inside(ring,at))AddTerminal(plan,room.Id,kinds[index++],at:at);}
        }
        if(index!=kinds.Length)throw new InvalidOperationException($"Floor fits {index} devices");return view with{Terminals=plan.Terminals.ToArray()};
    }
}
internal partial class CampusView
{
    internal void M06Default(){_yaw=.56f;_zoom=_targetZoom=StartingDistance(_snapshot);_pan=_targetPan=Vector3.Zero;SetInspection(true);PlaceCamera();}
}
