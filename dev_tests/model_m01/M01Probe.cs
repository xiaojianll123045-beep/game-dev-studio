using Godot;
using System;
using System.IO;
using System.Linq;
using System.Diagnostics;
using System.Threading.Tasks;

public partial class M01Probe : Node
{
    async Task M01Frame() => await ToSignal(RenderingServer.Singleton,RenderingServer.SignalName.FramePostDraw);
    public override async void _Ready()
    {
        GetTree().CreateTimer(240).Timeout += () => GetTree().Quit(2);
        try {
            GlobalSettings.EnsureLoaded(); Loc.Init(); GlobalSettings.NewGame=GlobalSettings.IndustryCareerStarted=GlobalSettings.TutorialCompleted=true;
            GlobalSettings.AutoSaveEnabled=GlobalSettings.LoadGame=GlobalSettings.SoundEnabled=GlobalSettings.MusicEnabled=false;
            var game=GD.Load<PackedScene>("res://scenes/main.tscn").Instantiate<GameManager>();
            game.EnableIndustryHeadless(); game.SetIndustryReplaySeed(42); game.Founder.HasCreated=true; game.Paused=true;
            await M01Frame(); AddChild(game); for(int i=0;i<180 && game.Engines.Count==0;i++) await M01Frame();
            game.Paused=true; game.ResMgr.SetCashDuringPlay(100_000_000,"cash_adjustment");
            if(OS.GetEnvironment("M01_PHASE")=="identity"){game.M01RoundTrip();GetTree().Quit();return;}
            var view=new CampusView{Size=new(1280,720)}; AddChild(view);
            string mode=OS.GetEnvironment("M01_PHASE");
            if(mode=="bench"){await M01Benchmark(view,game);GetTree().Quit();return;}
            if(mode=="real"){
                foreach(var e in CampusPresetData.All.Where(e=>e.Id is "BP02" or "BP07")){
                    var (overview,survey)=game.M01CompletedSite(e);
                    foreach(var (tag,snapshot) in new[]{("总览",overview),("施工",survey)}){
                        view.M01Default(snapshot);await M01Frame();await M01Frame();using var png=view.M01Image();
                        string dest=Path.Combine(ProjectSettings.GlobalizePath("res://"),"../../reports/M01/截图",$"后2-{e.Id}-实建{tag}.png");
                        if(png.SavePng(dest)!=Error.Ok)throw new IOException(dest);
                        if(tag=="总览"){
                            int index=Array.FindIndex(snapshot.Blocks,b=>b.PresetId==e.Id);
                            view.M01Camera(new(29+index%5*10,2,-3-index/5*9),14);
                            await M01Frame();await M01Frame();using var detail=view.M01Image();
                            if(detail.SavePng(dest.Replace("总览.png","总览定位.png"))!=Error.Ok)throw new IOException(dest);
                        }
                    }
                }
                GetTree().Quit();return;
            }
            string phase=mode switch {"generic"=>"前默认", "first"=>"一轮默认", "second"=>"后2", _=>throw new ArgumentException(mode)};
            var root=Path.GetFullPath(Path.Combine(ProjectSettings.GlobalizePath("res://"),"../../reports/M01/截图"));
            foreach(var entry in CampusPresetData.All.Take(10)) {
                var plan=game.M01Plan(entry); if(mode=="generic")for(int i=0;i<plan.Levels.Count;i++)plan.Levels[i]=plan.Levels[i] with{PresetId=null}; var blocks=plan.Levels.GroupBy(l=>l.Building).Select(g=>{
                    var l=g.First(); return new CampusBlock(entry.Configuration.Tags.StyleDecade,g.Count()){Building=g.Key,PresetId=l.PresetId,Wall=l.Wall,Roof=l.Roof,Window=l.Window,Glass=l.Glass,Structure=l.Structure};}).ToArray();
                var snap=new CampusRenderSnapshot(1970,1970,[],false,0,2,false,false,false,false,false,false,false,0,[],[],[],[],"brick",[],false,[],false,false,blocks,0){ExpansionPurchased=true};
                async Task Capture(string tag,CampusRenderSnapshot s,Vector3 center,float size){
                    view.M01Default(s); await M01Frame();await M01Frame();
                    using(var def=view.M01Image())if(def.SavePng(Path.Combine(root,$"{phase}-{entry.Id}-默认{tag}.png"))!=Error.Ok)throw new IOException(tag);
                    if(mode!="second")return;
                    view.M01Camera(center,size); await M01Frame();await M01Frame();
                    using var img=view.M01Image(); if(img.SavePng(Path.Combine(root,$"{phase}-{entry.Id}-{tag}.png"))!=Error.Ok)throw new IOException(tag);
                }
                await Capture("总览",snap,new(29+(blocks.Length-1)*5,2,-3),blocks.Length==1?13:23);
                if(entry.Id=="BP10") { view.M01Default(snap); for(int i=0;i<30;i++) await M01Frame();var timer=Stopwatch.StartNew();for(int i=0;i<120;i++)await M01Frame();GD.Print($"M01_PERF {120/timer.Elapsed.TotalSeconds:F2} fps {view.M01Count()} instances"); }
                foreach(var l in plan.Levels){
                    var rooms=plan.Spaces.Where(r=>r.Level==l.Id).ToArray();var ids=rooms.Select(r=>r.Id).ToHashSet();
                    var survey=new CampusSurveyView(l,rooms,plan.Openings.Where(o=>ids.Contains(o.From)||ids.Contains(o.To)).ToArray(),plan.Terminals.Where(t=>ids.Contains(t.Space)).ToArray(),plan.Awnings.Where(a=>a.Building==l.Building).ToArray(),0);
                    await Capture((l.Building==plan.Levels[0].Building?"施工":"翼"+l.Building+"施工")+l.Storey,snap with{Survey=survey},new(12,1,7),20);
                }
            }
            GD.Print("M01_CAPTURE_PASS");GetTree().Quit();
        } catch(Exception e){GD.PrintErr(e);GetTree().Quit(1);}
    }
}
internal partial class CampusView {
    internal void M01Camera(Vector3 center,float size){_camera.HOffset=0;_camera.Size=size;_camera.Position=center+new Vector3(19,23,34);_camera.LookAt(center);}
    internal void M01Default(CampusRenderSnapshot snapshot){
        Present(snapshot);SetInspection(snapshot.Survey!=null);
        _pan=_targetPan=Vector3.Zero;_zoom=_targetZoom=StartingDistance(snapshot);
        if(snapshot.Survey!=null)LocateSurvey(); Present(snapshot);
    }
    internal Image M01Image()=>_world.GetTexture().GetImage();
    internal int M01Count()=>_model.FindChildren("*","MultiMeshInstance3D",true,false).Cast<MultiMeshInstance3D>().Sum(n=>n.Multimesh?.InstanceCount??0);
}
public partial class GameManager {
    internal CampusBuildPlan M01Plan(CampusPresetData.Entry e){var p=MakeConstructionPresetPlan(e.Configuration,new(0,0),PresetLocation(e.Configuration.Tags.Location)); TagPresetLevels(p,null,e.Id);return p;}
    internal (CampusRenderSnapshot,CampusRenderSnapshot) M01CompletedSite(CampusPresetData.Entry e){
        if(InStarterGarage && !_roomMgr.MoveToBiggerHouse())throw new Exception("office upgrade");
        var bp=new CampusBlueprint(CampusPresetData.Schema,e.Scope,null,null){Id=e.Id,Preset=e.Configuration};
        SubmitPresetConstruction(bp,new(HomeRegion,"Studio",null,true),Enum.GetValues<CampusPresetStage>(),false,out int title,out _);
        var site=Estate.Sites(HomeRegion).Single(t=>t.Id==title);
        for(int i=0;i<50&&site.Work>0;i++){GameMonth++;AdvanceConstruction();}
        if(site.Work!=0)throw new Exception("unfinished "+e.Id);
        _campusRegion=HomeRegion;_campusGallery=false;
        _campusFloor=Estate.Floors.First(f=>f.TitleId==0&&f.Region==HomeRegion).Id;
        var overview=CampusSnapshot();if(overview.Survey!=null||!overview.Blocks.Any(b=>b.PresetId==e.Id))throw new Exception("overview "+e.Id);
        _campusFloor=Estate.Floors.First(f=>f.TitleId==title).Id;
        var survey=CampusSnapshot();if(survey.Survey?.Level.PresetId!=e.Id)throw new Exception("selection "+e.Id);
        GD.Print($"M01_REAL_PASS {e.Id} title={title} floor={_campusFloor} blocks={overview.Blocks.Length} finished={GameMonth}");return(overview,survey);
    }
    internal void M01RoundTrip(){if(InStarterGarage && !_roomMgr.MoveToBiggerHouse())throw new Exception("office upgrade");var e=CampusPresetData.All[0]; var bp=new CampusBlueprint(CampusPresetData.Schema,e.Scope,null,null){Id=e.Id,Preset=e.Configuration};
        SubmitPresetConstruction(bp,new(HomeRegion,"Studio",null,true),Enum.GetValues<CampusPresetStage>(),false,out int siteId,out _);
        void Check(string stage){var s=Estate.Sites(HomeRegion).Single(t=>t.Id==siteId);var ids=Estate.Floors.Where(f=>f.TitleId==siteId).Select(f=>f.Id).ToArray();var blocks=CampusBuildingsIn(HomeRegion).Where(b=>b.FloorIds.Intersect(ids).Any()).ToArray();if(s.Layout.Levels.Count!=2||s.Layout.Levels.Any(l=>l.PresetId!=e.Id)||blocks.Length!=1||blocks[0].PresetId!=e.Id)throw new Exception(stage);GD.Print("M01_ID_PASS "+stage);}
        Check("placed");var site=Estate.Sites(HomeRegion).Single(t=>t.Id==siteId);for(int i=0;i<50&&site.Work>0;i++){GameMonth++;AdvanceConstruction();}if(site.Work!=0)throw new Exception("work");Check("completed");
        string path=ProjectSettings.GlobalizePath("user://M01-roundtrip.json");if(!SaveGame(path)||!LoadGame(path))throw new Exception("save/load");Check("loaded");}
}
