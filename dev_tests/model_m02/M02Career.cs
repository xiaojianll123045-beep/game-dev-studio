using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Godot;

public partial class M02Probe
{
    private async Task M02Save(CampusView view,string file) {
        for(int i=0;i<5;i++)await ToSignal(RenderingServer.Singleton,RenderingServer.SignalName.FramePostDraw);
        using var image=view.M02Image(); if(image.SavePng(file)!=Error.Ok)throw new IOException(file);
    }
    private async Task M02Career(CampusView view,string dir) {
        GlobalSettings.EnsureLoaded();Loc.Init();GlobalSettings.IndustryCareerStarted=GlobalSettings.NewGame=true;
        GlobalSettings.LoadGame=false;GlobalSettings.TutorialCompleted=true;GlobalSettings.AutoSaveEnabled=false;
        GlobalSettings.CustomSavePath="";StudioSaveLibrary.ActivePath=null;
        var game=GD.Load<PackedScene>("res://scenes/main.tscn").Instantiate<GameManager>();
        game.EnableIndustryHeadless();game.SetIndustryReplaySeed(42);game.SetCareerOpening(2000,"NA","10000000");
        game.Founder.HasCreated=true;game.Paused=true;GetTree().Root.CallDeferred(Node.MethodName.AddChild,game);
        for(int i=0;i<240 && game.Engines.Count==0;i++)await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);
        if(game.Engines.Count==0)throw new Exception("Career startup");game.SetProcess(false);
        foreach(string id in new[]{"BP11","BP12"}) {
            var (overview,floor)=game.M02Build(id);
            view.M02Default(overview,true);await M02Save(view,Path.Combine(dir,$"后2-{id}-实建总览.png"));
            int index=Array.FindIndex(overview.Blocks,b=>b.PresetId==id);
            view.M02Frame(new(29+index%5*10,overview.Blocks[index].Floors*.9f,-3-index/5*9),13);
            await M02Save(view,Path.Combine(dir,$"后2-{id}-实建楼栋近景.png"));
            view.M02Default(floor,true);await M02Save(view,Path.Combine(dir,$"后2-{id}-实建施工.png"));
        }
    }
}
public partial class GameManager
{
    internal (CampusRenderSnapshot,CampusRenderSnapshot) M02Build(string id) {
        if(InStarterGarage && !_roomMgr.TryPurchaseStudioExpansion())throw new Exception("Expansion purchase");
        _campusRegion=HomeRegion;_campusOwner="Studio";_campusPage=CampusShelf.Property;
        var entry=CampusPresetData.All.Single(e=>e.Id==id);
        var package=new CampusBlueprint(CampusPresetData.Schema,entry.Scope,null,null){Id=id,Preset=entry.Configuration};
        var target=new PresetDestination(HomeRegion,"Studio",null,true);
        var quote=QuoteCampusPreset(package,target,package.Preset.Stages(package.Scope).ToArray());
        string reason=PresetOrderReason(package,target,quote);
        if(reason!=null||!SubmitCampusPreset(package,target))throw new InvalidOperationException($"{id} order {reason}");
        var site=Estate.Sites(HomeRegion).Single(s=>s.Layout.Levels.Any(l=>l.PresetId==id));int months=site.Work;
        for(int i=0;site.Work>0&&i<48;i++){GameMonth++;AdvanceConstruction();}
        if(months==0||site.Work!=0||site.Job!=null)throw new InvalidOperationException("Construction did not settle");
        _campusFloor=Estate.Floors.First(f=>f.TitleId==site.Id).Id;
        var floor=CampusSnapshot();if(floor.Survey?.Level.PresetId!=id)throw new Exception("Missing survey tag");
        _campusFloor=Estate.Floors.FirstOrDefault(f=>f.TitleId!=site.Id && SurveyView(f)==null)?.Id ?? 0;
        var overview=CampusSnapshot();if(overview.Survey!=null || !overview.Blocks.Any(b=>b.PresetId==id))throw new Exception("Missing overview block");
        GD.Print($"M02 BUILT {id} site={site.Id} months={months} work={site.Work} job=null floor={floor.Floor} price={quote.CapitalCost} blocks={string.Join(',',overview.Blocks.Select(b=>b.PresetId))}");
        return (overview,floor);
    }
}
