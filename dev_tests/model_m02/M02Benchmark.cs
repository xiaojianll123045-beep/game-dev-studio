using Godot;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;

public partial class M02Probe
{
    private async Task M02Benchmark(CampusView view,GameManager game) {
        CampusRenderSnapshot heavyFloor=null,tower=null;
        int most=0;
        foreach(var e in CampusPresetData.All.Skip(10).Take(10)) {
            var plan=game.M02Plan(e);
            var blocks=plan.Levels.GroupBy(l=>l.Building).Select(g=>new CampusBlock(e.Configuration.Tags.StyleDecade,g.Count()){
                Building=g.Key,PresetId=e.Id,Wall=g.First().Wall,Roof=g.First().Roof,Glass=g.First().Glass,Window=g.First().Window,Structure=g.First().Structure,QuietFloors=g.Select((_,i)=>i==5).ToArray()}).ToArray();
            var snapshot=new CampusRenderSnapshot(1999,1990,[],false,0,blocks.Sum(b=>b.Floors)+1,false,false,false,false,false,false,false,0,[],[],[],[],"brick",[],false,[],false,false,blocks,0){ExpansionPurchased=true};
            if(e.Id=="BP19")tower=snapshot;
            foreach(var l in plan.Levels){
                var rooms=plan.Spaces.Where(s=>s.Level==l.Id).ToArray();var ids=rooms.Select(r=>r.Id).ToHashSet();
                var survey=new CampusSurveyView(l,rooms,plan.Openings.Where(o=>ids.Contains(o.From)||ids.Contains(o.To)).ToArray(),plan.Terminals.Where(t=>ids.Contains(t.Space)).ToArray(),plan.Awnings.Where(a=>a.Building==l.Building).ToArray(),0);
                var floor=snapshot with {Survey=survey};view.M02Default(floor,true);int count=view.M02Count();if(count>most){most=count;heavyFloor=floor;}
                await ToSignal(RenderingServer.Singleton,RenderingServer.SignalName.FramePostDraw);
            }
        }
        foreach(var active in new[]{heavyFloor,tower}){
            string scene=active.Survey is {} f?$"{f.Level.PresetId}-floor-{f.Level.Storey}":"BP19-overview";
            var baseline=active with {Blocks=active.Blocks.Select(b=>b with {PresetId=null}).ToArray(),Survey=active.Survey is {} v?v with {Level=v.Level with {PresetId=null}}:null};
            var samples=new[]{new List<double>(),new List<double>()};int[] instances=new int[2];
            foreach(int version in new[]{0,1,1,0,0,1}){
                view.M02Default(version==0?baseline:active,true);instances[version]=view.M02Count();
                for(int i=0;i<15;i++)await ToSignal(RenderingServer.Singleton,RenderingServer.SignalName.FramePostDraw);
                var time=Stopwatch.StartNew();int frames=0;
                do{await ToSignal(RenderingServer.Singleton,RenderingServer.SignalName.FramePostDraw);frames++;}while(time.Elapsed.TotalSeconds<4);
                samples[version].Add(frames/time.Elapsed.TotalSeconds);
            }
            GD.Print($"M02 PAIRED {scene} before={string.Join(',',samples[0].Select(x=>x.ToString("F2")))} after={string.Join(',',samples[1].Select(x=>x.ToString("F2")))} instances={instances[0]}/{instances[1]}");
        }
    }
}
