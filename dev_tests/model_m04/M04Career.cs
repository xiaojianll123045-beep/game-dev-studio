using Godot;
using System;
using System.Linq;
using System.IO;
using System.Threading.Tasks;

public partial class M04Probe
{
    private async Task M04Career(CampusView view)
    {
        GlobalSettings.EnsureLoaded(); Loc.Init();
        GlobalSettings.IndustryCareerStarted=GlobalSettings.NewGame=true;
        GlobalSettings.LoadGame=GlobalSettings.AutoSaveEnabled=false;
        GlobalSettings.CustomSavePath=""; StudioSaveLibrary.ActivePath=null;
        GlobalSettings.TutorialCompleted=true;
        var game=GD.Load<PackedScene>("res://scenes/main.tscn").Instantiate<GameManager>();
        game.EnableIndustryHeadless();game.SetIndustryReplaySeed(42);game.Founder.HasCreated=true;game.Paused=true;
        await M04Draw();GetTree().Root.AddChild(game);
        for(int i=0;i<180 && game.Engines.Count==0;i++)await M04Draw();
        game.Paused=true;game.GetNode<TutorialManager>("TutorialManager").SkipAll();
        game.M04Setup();
        foreach(string id in new[]{"BP32","BP37"}){
            var shots=game.M04Order(id);
            foreach(var shot in shots){view.M04Default(shot.Site);for(int i=0;i<6;i++)await M04Draw();
                using var image=view.M04Image();string path=ProjectSettings.GlobalizePath($"res://../../reports/M04/截图/后2-{id}-实建{shot.Mode}.png");
                if(image.SavePng(path)!=Error.Ok)throw new IOException(path);
                if(shot.Mode=="总览"){
                    int index=Array.FindIndex(shot.Site.Blocks,b=>b.PresetId==id);
                    var block=shot.Site.Blocks[index];
                    view.M04Shot(shot.Site,new(29+index%5*10,block.Floors*.93f,-3-index/5*9),15);
                    for(int i=0;i<5;i++)await M04Draw();
                    using var close=view.M04Image();if(close.SavePng(path.Replace("实建总览","实建楼栋"))!=Error.Ok)throw new IOException();
                }
            }
        }
    }
}
public partial class GameManager
{
    internal void M04Setup(){_calendar=new(0,0,2030,StudioScenarioKind.Industry);IndustryTech.InitializeHistoricalStart(_calendar);_res.SetCashDuringPlay(1000000000,"cash_adjustment");if(!_roomMgr.TryPurchaseStudioExpansion())throw new Exception("studio expansion");_campusRegion=HomeRegion;}
    internal (string Mode,CampusRenderSnapshot Site)[] M04Order(string id){
        var package=CampusPresetChoices().Single(c=>c.Package.Id==id).Package;
        double cost=SubmitPresetConstruction(package,new(HomeRegion,"Studio",null,true),package.Preset.Stages(package.Scope).ToArray(),false,out int siteId,out _);
        var title=Estate.Sites().Single(s=>s.Id==siteId);int months=0;
        while(title.Work>0 && months++<120){GameMonth++;AdvanceConstruction();}
        if(title.Work!=0 || cost<=0)throw new InvalidOperationException(id+" work or debit");
        _campusFloor=Estate.Floors.First(f=>f.TitleId==siteId).Id;var survey=CampusSnapshot();
        _campusFloor=Estate.Floors.First(f=>f.TitleId==0 || f.Id==1).Id;var overview=CampusSnapshot();
        if(survey.Survey?.Level.PresetId!=id || !overview.Blocks.Any(b=>b.PresetId==id)||overview.Survey!=null)throw new InvalidOperationException(id+" snapshot identity");
        GD.Print($"M04CAREER {id} site={siteId} months={months} paid={cost} floor={survey.Floor} work={title.Work} blocks={overview.Blocks.Length}");
        return [("施工",survey),("总览",overview)];
    }
}
