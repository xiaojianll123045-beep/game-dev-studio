using Godot;
using System;
using System.Linq;
using System.Threading.Tasks;
using System.Diagnostics;
using System.Collections.Generic;

public partial class M01Probe
{
    // Hold the window, driver, camera, resolution and competing process load as close as possible.
    // Alternate order to avoid always sampling the original during warm-up or the new art last.
    private async Task M01Benchmark(CampusView view,GameManager game)
    {
        var candidates=new List<(string Tag,CampusRenderSnapshot Scene,int Instances)>();
        foreach(var e in CampusPresetData.All.Take(10)){
            var plan=game.M01Plan(e);
            var blocks=plan.Levels.GroupBy(l=>l.Building).Select(g=>{
                var l=g.First();return new CampusBlock(e.Configuration.Tags.StyleDecade,g.Count()){
                    Building=g.Key,PresetId=l.PresetId,Wall=l.Wall,Glass=l.Glass,Window=l.Window,Structure=l.Structure,Roof=l.Roof};}).ToArray();
            var snapshot=new CampusRenderSnapshot(1970,1970,[],false,0,2,false,false,false,false,false,false,false,0,[],[],[],[],"brick",[],false,[],false,false,blocks,0){ExpansionPurchased=true};
            void Add(string tag,CampusRenderSnapshot s){view.M01Default(s);candidates.Add((tag,s,view.M01Count()));}
            Add(e.Id,snapshot);
            foreach(var l in plan.Levels){
                var spaces=plan.Spaces.Where(r=>r.Level==l.Id).ToArray();var ids=spaces.Select(r=>r.Id).ToHashSet();
                Add($"{e.Id}/{l.Building}/{l.Storey}",snapshot with{Survey=new(l,spaces,plan.Openings.Where(o=>ids.Contains(o.From)||ids.Contains(o.To)).ToArray(),plan.Terminals.Where(t=>ids.Contains(t.Space)).ToArray(),plan.Awnings.Where(a=>a.Building==l.Building).ToArray(),0)});
            }
        }
        var cases=candidates.GroupBy(c=>c.Scene.Survey!=null).Select(g=>g.MaxBy(c=>c.Instances)).Append(candidates.First(c=>c.Tag=="BP10")).DistinctBy(c=>c.Tag);
        foreach(var test in cases){
            var scene=test.Scene;var generic=scene with{Blocks=scene.Blocks.Select(b=>b with{PresetId=null}).ToArray(),Survey=scene.Survey is {} survey?survey with{Level=survey.Level with{PresetId=null}}:null};
            double[][] fps=[new double[5],new double[5]];int[] counts=new int[2];
            for(int pair=0;pair<5;pair++)for(int slot=0;slot<2;slot++){
                int variant=(pair+slot)%2;view.M01Default(variant==0?generic:scene);counts[variant]=view.M01Count();
                for(int k=0;k<45;k++)await M01Frame();var timer=Stopwatch.StartNew();
                for(int k=0;k<200;k++)await M01Frame();fps[variant][pair]=200/timer.Elapsed.TotalSeconds;
            }
            double before=fps[0].Order().ElementAt(2),after=fps[1].Order().ElementAt(2);
            GD.Print($"M01_BENCH {test.Tag} baseline={before:F2}/{counts[0]} final={after:F2}/{counts[1]} retained={after/before:P1} samples={string.Join(',',fps[0].Select(f=>f.ToString("F1")))} vs {string.Join(',',fps[1].Select(f=>f.ToString("F1")))}");
        }
    }
}
